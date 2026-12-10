using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DOL.Events;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// Relic capture/loss reactions. The texts live in relic-chat.json; a missing or invalid file
/// disables only these messages, never the rest of the server chat.
/// </summary>
public static class AutonomousRelicChat
{
    public const string FileName = "relic-chat.json";
    private const int MaxPendingLines = 256;
    private static readonly object Sync = new();
    private static readonly Logger Log = LoggerManager.Create(typeof(AutonomousRelicChat));
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    [ServerProperties.ServerProperty("autonomous", "relic_chat_enabled",
        "Relic capture and loss chat reactions. Set in the launcher Options tab.", true)]
    public static bool Enabled = true;

    private static RelicChatFile _file;
    private static Dictionary<string, string[]> _pools = new(StringComparer.Ordinal);
    private static Dictionary<string, ShuffleBag> _bags = new(StringComparer.Ordinal);
    private static Dictionary<GameRelic, LossInfo> _losses = new(ReferenceEqualityComparer.Instance);
    private static Dictionary<eRealm, long> _nextRealmDue = new();
    private static readonly List<PendingLine> Pending = new();
    private static bool _handlersRegistered;

    private sealed class RelicChatFile
    {
        public RelicChatFile() { }

        public int Version { get; set; }
        public int MinBots { get; set; } = 3;
        public int MaxBots { get; set; } = 5;
        public int MinDelayMs { get; set; } = 1000;
        public int MaxDelayMs { get; set; } = 3000;
        public int QueueGapMs { get; set; } = 1500;
        public Dictionary<string, List<string>> Pools { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed record LossInfo(eRealm Realm, string Keep);
    private sealed record Line(GameBot Speaker, string Text);
    private sealed record PendingLine(long DueAt, string Speaker, eRealm Realm, string Text);

    [GameServerStartedEvent]
    public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
    {
        Load();
        lock (Sync)
        {
            if (_handlersRegistered) return;
            GameEventMgr.AddHandlerUnique(RelicPadEvent.RelicStolen, OnRelicStolen);
            GameEventMgr.AddHandlerUnique(RelicPadEvent.RelicMounted, OnRelicMounted);
            _handlersRegistered = true;
        }
    }

    [GameServerStoppedEvent]
    public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
    {
        lock (Sync)
        {
            if (_handlersRegistered)
            {
                GameEventMgr.RemoveHandler(RelicPadEvent.RelicStolen, OnRelicStolen);
                GameEventMgr.RemoveHandler(RelicPadEvent.RelicMounted, OnRelicMounted);
                _handlersRegistered = false;
            }
            Pending.Clear();
            _file = null;
            _pools.Clear();
            _bags.Clear();
            _losses.Clear();
            _nextRealmDue.Clear();
        }
    }

    private static void Load()
    {
        string path = Path.Combine(AppContext.BaseDirectory, FileName);
        lock (Sync)
        {
            Pending.Clear();
            _file = null;
            _pools = new(StringComparer.Ordinal);
            _bags = new(StringComparer.Ordinal);
            _losses = new(ReferenceEqualityComparer.Instance);
            _nextRealmDue = new();
        }

        try
        {
            EnsureDefaultFile(path);
            if (!File.Exists(path))
            {
                Log.Warn($"RELIC_CHAT file missing: relic messages disabled ({path})");
                return;
            }

            RelicChatFile file = JsonSerializer.Deserialize<RelicChatFile>(File.ReadAllText(path), JsonOptions);
            if (file == null || file.Version != 1)
                throw new InvalidDataException("Unsupported relic chat version.");
            if (file.MinBots < 1 || file.MaxBots < file.MinBots ||
                file.MinDelayMs < 0 || file.MaxDelayMs < file.MinDelayMs || file.QueueGapMs < 0)
                throw new InvalidDataException("Invalid bot count or timing.");

            var pools = new Dictionary<string, string[]>(StringComparer.Ordinal);
            var bags = new Dictionary<string, ShuffleBag>(StringComparer.Ordinal);
            foreach (var entry in file.Pools ?? new Dictionary<string, List<string>>())
            {
                string[] pool = (entry.Value ?? new List<string>())
                    .Where(message => !string.IsNullOrWhiteSpace(message))
                    .Select(message => message.Trim())
                    .ToArray();
                if (pool.Length == 0) continue;
                pools[entry.Key] = pool;
                bags[entry.Key] = new ShuffleBag(pool);
            }

            lock (Sync)
            {
                _file = file;
                _pools = pools;
                _bags = bags;
            }
            Log.Info($"RELIC_CHAT loaded pools={pools.Count} bots={file.MinBots}-{file.MaxBots}");
        }
        catch (Exception exception)
        {
            lock (Sync)
            {
                _file = null;
                _pools.Clear();
                _bags.Clear();
            }
            Log.Error($"RELIC_CHAT could not load {path}; relic messages disabled", exception);
        }
    }

    /// <summary>
    /// Writes the embedded default next to the server only when the file is missing. An existing
    /// file, edited by the owner, is never overwritten.
    /// </summary>
    private static void EnsureDefaultFile(string path)
    {
        if (File.Exists(path))
            return;

        var assembly = typeof(AutonomousRelicChat).Assembly;
        string resource = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(FileName, StringComparison.OrdinalIgnoreCase));
        if (resource == null)
            return;

        using Stream source = assembly.GetManifestResourceStream(resource);
        if (source == null)
            return;
        using FileStream destination = File.Create(path);
        source.CopyTo(destination);
        Log.Info($"RELIC_CHAT default file written: {path}");
    }

    private static void OnRelicStolen(DOLEvent e, object sender, EventArgs args)
    {
        if (!Enabled || args is not RelicPadEventArgs { Relic: not null } changed ||
            sender is not GameRelicPad pad || changed.Actor is not { } actor)
            return;

        eRealm loserRealm = pad.Realm;
        eRealm capturerRealm = actor.Realm;
        if (loserRealm == eRealm.None || capturerRealm == eRealm.None || loserRealm == capturerRealm)
            return;

        lock (Sync)
            _losses[changed.Relic] = new LossInfo(loserRealm, pad.Name);

        Schedule(changed.Relic, loserRealm, pad.Name, capturerRealm, actor.Name, null, mounted: false);
    }

    private static void OnRelicMounted(DOLEvent e, object sender, EventArgs args)
    {
        if (!Enabled || args is not RelicPadEventArgs { Relic: not null } changed ||
            sender is not GameRelicPad pad || changed.Actor is not { } actor)
            return;

        eRealm capturerRealm = pad.Realm;
        if (capturerRealm == eRealm.None) return;

        LossInfo loss;
        lock (Sync)
        {
            _losses.TryGetValue(changed.Relic, out loss);
            _losses.Remove(changed.Relic);
        }

        eRealm loserRealm = loss?.Realm ?? changed.Relic.LastRealm;
        if (loserRealm == eRealm.None || loserRealm == capturerRealm) return;
        string loserKeep = string.IsNullOrWhiteSpace(loss?.Keep) ? "an enemy relic keep" : loss.Keep;
        Schedule(changed.Relic, loserRealm, loserKeep, capturerRealm, actor.Name, pad.Name, mounted: true);
    }

    private static void Schedule(GameRelic relic, eRealm loserRealm, string loserKeep, eRealm capturerRealm,
        string capturer, string destinationKeep, bool mounted)
    {
        lock (Sync)
        {
            if (_file == null || !Enabled) return;

            long now = GameLoop.GameLoopTime;
            string suffix = mounted ? "mounted" : "stolen";
            var batches = new List<(eRealm Realm, List<Line> Lines)>();
            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                string perspective = realm == capturerRealm ? "capture" : realm == loserRealm ? "loss" : "observer";
                string normalKey = $"{perspective}_{suffix}";
                string kingKey = $"king_{perspective}_{suffix}";
                GameBot king = RealmCrownTracker.Current?.King(realm);
                var tokens = Tokens(realm, loserRealm, loserKeep, capturerRealm, capturer, relic, destinationKeep);
                var lines = new List<Line>();
                lines.AddRange(ChooseNormal(realm, normalKey, tokens));
                if (ChooseKing(kingKey, king, tokens) is { } kingLine)
                    lines.Add(kingLine);
                if (lines.Count > 0)
                    batches.Add((realm, lines));
            }

            if (batches.Count == 0) return;
            int total = batches.Sum(batch => batch.Lines.Count);
            if (Pending.Count + total > MaxPendingLines) return;

            foreach (var batch in batches)
            {
                long at = Math.Max(now + 1000, _nextRealmDue.TryGetValue(batch.Realm, out long due) ? due : 0);
                foreach (Line line in batch.Lines)
                {
                    Pending.Add(new PendingLine(at, line.Speaker.Name, batch.Realm, line.Text));
                    at += Random.Shared.Next(_file.MinDelayMs, _file.MaxDelayMs + 1);
                }
                _nextRealmDue[batch.Realm] = at + _file.QueueGapMs;
            }
        }
    }

    private static IEnumerable<Line> ChooseNormal(eRealm realm, string poolKey,
        IReadOnlyDictionary<string, string> tokens)
    {
        if (!_pools.TryGetValue(poolKey, out string[] pool) || pool.Length == 0 ||
            !_bags.TryGetValue(poolKey, out ShuffleBag bag))
            return Array.Empty<Line>();

        GameBot[] bots = AutonomousBotRegistry.Snapshot()
            .Where(bot => bot != null && bot.Realm == realm && bot.IsAutonomousWorldBot &&
                          !bot.IsTemporaryGroupHelper && !RealmCrownTracker.IsKing(bot) &&
                          bot.IsAlive && bot.ObjectState == GameObject.eObjectState.Active)
            .ToArray();
        if (bots.Length == 0) return Array.Empty<Line>();

        int wanted = Random.Shared.Next(_file.MinBots, _file.MaxBots + 1);
        int count = Math.Min(wanted, Math.Min(bots.Length, pool.Length));
        if (count <= 0) return Array.Empty<Line>();
        Shuffle(bots);

        List<string> messages = bag.Draw(count);
        var lines = new List<Line>(messages.Count);
        for (int i = 0; i < messages.Count; i++)
            lines.Add(new Line(bots[i], Fill(messages[i], tokens)));
        return lines;
    }

    private static Line ChooseKing(string poolKey, GameBot king, IReadOnlyDictionary<string, string> tokens)
    {
        if (king == null || !king.IsAlive || king.ObjectState != GameObject.eObjectState.Active ||
            !_pools.TryGetValue(poolKey, out string[] pool) || pool.Length == 0 ||
            !_bags.TryGetValue(poolKey, out ShuffleBag bag))
            return null;

        List<string> messages = bag.Draw(1);
        return messages.Count == 0 ? null : new Line(king, Fill(messages[0], tokens));
    }

    private static IReadOnlyDictionary<string, string> Tokens(eRealm realm, eRealm loserRealm,
        string loserKeep, eRealm capturerRealm, string capturer, GameRelic relic, string destinationKeep)
    {
        string capturerName = string.IsNullOrWhiteSpace(capturer) ? "an unknown hero" : capturer;
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["{relic}"] = string.IsNullOrWhiteSpace(relic.Name) ? "the relic" : relic.Name,
            ["{relicType}"] = relic.RelicType == eRelicType.Strength ? "Strength" : "Magic",
            ["{realm}"] = GlobalConstants.RealmToName(realm),
            ["{loserRealm}"] = GlobalConstants.RealmToName(loserRealm),
            ["{loserKeep}"] = string.IsNullOrWhiteSpace(loserKeep) ? "an enemy relic keep" : loserKeep,
            ["{capturerRealm}"] = GlobalConstants.RealmToName(capturerRealm),
            ["{capturer}"] = capturerName,
            ["{carrier}"] = capturerName,
            ["{destinationKeep}"] = string.IsNullOrWhiteSpace(destinationKeep) ? "an unknown relic keep" : destinationKeep,
        };
    }

    private static string Fill(string text, IReadOnlyDictionary<string, string> tokens)
    {
        foreach (var pair in tokens)
            text = text.Replace(pair.Key, pair.Value, StringComparison.OrdinalIgnoreCase);
        return text;
    }

    /// <summary>Sends the lines whose time has come. Called from the population-wide coordinator pulse.</summary>
    public static void Pulse(long now)
    {
        if (!Enabled)
        {
            lock (Sync) Pending.Clear();
            return;
        }

        List<PendingLine> due;
        lock (Sync)
        {
            if (_file == null || Pending.Count == 0) return;
            due = Pending.Where(line => line.DueAt <= now).OrderBy(line => line.DueAt).ToList();
            if (due.Count == 0) return;
            Pending.RemoveAll(line => line.DueAt <= now);
        }

        foreach (PendingLine line in due)
        {
            if (!AutonomousBotChatCoordinator.HasFactionAudience(line.Realm)) continue;
            AutonomousBotChatCoordinator.BroadcastFaction(line.Speaker, line.Realm, line.Text);
        }
    }

    private static void Shuffle<T>(T[] items)
    {
        for (int i = items.Length - 1; i > 0; i--)
        {
            int j = Random.Shared.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    private sealed class ShuffleBag
    {
        private readonly string[] _pool;
        private readonly List<string> _bag = new();

        public ShuffleBag(string[] pool)
        {
            _pool = pool;
        }

        public List<string> Draw(int count)
        {
            count = Math.Min(count, _pool.Length);
            var result = new List<string>(count);
            var used = new HashSet<string>(StringComparer.Ordinal);
            int guard = _pool.Length * 4;
            while (result.Count < count && guard-- > 0)
            {
                if (_bag.Count == 0) Refill();
                string item = _bag[^1];
                _bag.RemoveAt(_bag.Count - 1);
                if (used.Add(item)) result.Add(item);
            }
            return result;
        }

        private void Refill()
        {
            _bag.Clear();
            _bag.AddRange(_pool);
            for (int i = _bag.Count - 1; i > 0; i--)
            {
                int j = Random.Shared.Next(i + 1);
                (_bag[i], _bag[j]) = (_bag[j], _bag[i]);
            }
        }
    }
}
