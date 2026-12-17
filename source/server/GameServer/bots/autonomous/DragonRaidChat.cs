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
/// Dragon raid victory/defeat reactions for the raiding realm. The texts live in dragon-chat.json;
/// a missing or invalid file disables only these messages, never the rest of the server chat.
/// </summary>
public static class DragonRaidChat
{
    public const string FileName = "dragon-chat.json";
    private const int MaxPendingLines = 256;
    private static readonly object Sync = new();
    private static readonly Logger Log = LoggerManager.Create(typeof(DragonRaidChat));
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly List<PendingLine> Pending = new();
    private static readonly Dictionary<eRealm, long> NextRealmDue = new();

    private static ChatFile _file;
    private static Dictionary<string, string[]> _pools = new(StringComparer.Ordinal);
    private static Dictionary<string, ShuffleBag> _bags = new(StringComparer.Ordinal);

    [ServerProperty("autonomous", "dragon_chat_enabled",
        "Dragon raid victory and defeat chat reactions (server property).", true)]
    public static bool Enabled = true;

    private sealed class ChatFile
    {
        public ChatFile() { }

        public int Version { get; set; }
        public int MinBots { get; set; } = 3;
        public int MaxBots { get; set; } = 5;
        public int MinDelayMs { get; set; } = 1000;
        public int MaxDelayMs { get; set; } = 3000;
        public int QueueGapMs { get; set; } = 1500;
        public Dictionary<string, List<string>> Pools { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed record Line(GameBot Speaker, string Text);
    private sealed record PendingLine(long DueAt, string Speaker, eRealm Realm, string Text);

    [GameServerStartedEvent]
    public static void OnServerStarted(DOLEvent e, object sender, EventArgs args) => Load();

    [GameServerStoppedEvent]
    public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
    {
        lock (Sync)
        {
            Pending.Clear();
            _file = null;
            _pools.Clear();
            _bags.Clear();
            NextRealmDue.Clear();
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
            NextRealmDue.Clear();
        }

        try
        {
            EnsureDefaultFile(path);
            if (!File.Exists(path))
            {
                Log.Warn($"DRAGON_CHAT file missing: dragon messages disabled ({path})");
                return;
            }

            ChatFile file = JsonSerializer.Deserialize<ChatFile>(File.ReadAllText(path), JsonOptions);
            if (file == null || file.Version != 1)
                throw new InvalidDataException("Unsupported dragon chat version.");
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
            Log.Info($"DRAGON_CHAT loaded pools={pools.Count} bots={file.MinBots}-{file.MaxBots}");
        }
        catch (Exception exception)
        {
            lock (Sync)
            {
                _file = null;
                _pools.Clear();
                _bags.Clear();
            }
            Log.Error($"DRAGON_CHAT could not load {path}; dragon messages disabled", exception);
        }
    }

    /// <summary>
    /// Writes a source-controlled default next to the server the first time only. An existing file,
    /// edited by the owner, is never overwritten.
    /// </summary>
    private static void EnsureDefaultFile(string path)
    {
        if (File.Exists(path))
            return;

        var assembly = typeof(DragonRaidChat).Assembly;
        string resource = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(FileName, StringComparison.OrdinalIgnoreCase));
        if (resource == null)
            return;

        using Stream source = assembly.GetManifestResourceStream(resource);
        if (source == null)
            return;
        using FileStream destination = File.Create(path);
        source.CopyTo(destination);
        Log.Info($"DRAGON_CHAT default file written: {path}");
    }

    /// <summary>Records the chat reaction for a finished dragon raid, victory or defeat.</summary>
    public static void Schedule(string dragonName, eRealm realm, bool success)
    {
        if (!Enabled || realm is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia))
            return;
        string dragon = string.IsNullOrWhiteSpace(dragonName) ? "the dragon" : dragonName.Trim();

        lock (Sync)
        {
            if (_file == null)
                return;

            long now = GameLoop.GameLoopTime;
            string perspective = success ? "victory" : "defeat";
            string kingKey = "king_" + perspective;
            var tokens = Tokens(realm, dragon);
            var lines = new List<Line>();
            lines.AddRange(ChooseNormal(realm, perspective, tokens));
            if (ChooseKing(kingKey, RealmCrownTracker.Current?.King(realm), tokens) is { } kingLine)
                lines.Add(kingLine);

            if (lines.Count == 0)
                return;
            if (Pending.Count + lines.Count > MaxPendingLines)
                return;

            long at = Math.Max(now + 1000, NextRealmDue.TryGetValue(realm, out long due) ? due : 0);
            foreach (Line line in lines)
            {
                Pending.Add(new PendingLine(at, line.Speaker.Name, realm, line.Text));
                at += Random.Shared.Next(_file.MinDelayMs, _file.MaxDelayMs + 1);
            }
            NextRealmDue[realm] = at + _file.QueueGapMs;
        }
    }

    /// <summary>Draws up to <paramref name="count"/> distinct lines from a pool; exposed for the pool-selection test.</summary>
    public static IReadOnlyList<string> DrawPool(string[] pool, int count)
    {
        if (pool == null || pool.Length == 0 || count <= 0)
            return Array.Empty<string>();
        return new ShuffleBag(pool).Draw(count);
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
        if (bots.Length == 0)
            return Array.Empty<Line>();

        int wanted = Random.Shared.Next(_file.MinBots, _file.MaxBots + 1);
        int count = Math.Min(wanted, Math.Min(bots.Length, pool.Length));
        if (count <= 0)
            return Array.Empty<Line>();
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

    private static IReadOnlyDictionary<string, string> Tokens(eRealm realm, string dragonName) =>
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["{dragon}"] = string.IsNullOrWhiteSpace(dragonName) ? "the dragon" : dragonName,
            ["{realm}"] = GlobalConstants.RealmToName(realm),
        };

    private static string Fill(string text, IReadOnlyDictionary<string, string> tokens)
    {
        foreach (var pair in tokens)
            text = text.Replace(pair.Key, pair.Value, StringComparison.OrdinalIgnoreCase);
        return text;
    }

    /// <summary>Fills one line with the dragon tokens; used by the scheduled pools and by tests.</summary>
    public static string Format(string text, eRealm realm, string dragonName) =>
        Fill(text, Tokens(realm, dragonName));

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
