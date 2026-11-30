using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.Database.Attributes;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// Durable parking state for autonomous bots. The dashboard owns Desired; the server owns
/// Effective and Pausable. This table is separate from offline_world_bots because the periodic
/// character snapshot rewrites that row in full (see GameBot.PrepareAutonomousStateSnapshot).
/// </summary>
public static class AutonomousBotParking
{
    public const string ActiveState = "active";
    public const string ParkedState = "parked";
    public const string PendingState = "pending";

    private static readonly Logger Log = LoggerManager.Create(typeof(AutonomousBotParking));
    private static readonly ConcurrentDictionary<long, (bool Pausable, bool InGroup)> Pausable = new();

    /// <summary>A bot may be parked only in a true town-idle pause, out of combat, solo and outside a battleground.</summary>
    public static bool CanPark(bool online, bool alive, bool inCombat, bool inGroup, bool inBattleground, bool intentionalTownIdle) =>
        online && alive && !inCombat && !inGroup && !inBattleground && intentionalTownIdle;

    public static HashSet<long> DesiredParked()
    {
        try
        {
            return DOLDB<OfflineBotParkingRecord>
                .SelectObjects(DB.Column("Desired").IsEqualTo(ParkedState))
                .Select(row => row.BotId)
                .ToHashSet();
        }
        catch (Exception exception)
        {
            Log.Error("Could not read the desired parked bots", exception);
            return new HashSet<long>();
        }
    }

    public static bool IsDesiredParked(long botId)
    {
        try
        {
            OfflineBotParkingRecord row = Find(botId);
            return row != null && string.Equals(row.Desired, ParkedState, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception)
        {
            Log.Error($"Could not read the parking state of bot {botId}", exception);
            return false;
        }
    }

    /// <summary>
    /// Town-idle start/end hook. Called on every town-idle tick, so the in-memory cache keeps the
    /// database write to the transition only. Never creates a row just to clear a flag.
    /// </summary>
    public static void SetPausable(GameBot bot, bool pausable)
    {
        if (bot == null || bot.DatabaseID <= 0) return;
        bool inGroup = bot.Group != null;
        bool effective = pausable && !inGroup;
        bool hasCache = Pausable.TryGetValue(bot.DatabaseID, out var cached);
        if (hasCache && cached.Pausable == effective && cached.InGroup == inGroup) return;
        if (!pausable && !hasCache) return;

        lock (AutonomousBotStatusPersistence.DatabaseWriteLock)
        {
            OfflineBotParkingRecord row = Find(bot.DatabaseID);
            if (row == null)
            {
                if (!pausable) return;
                row = GetOrCreateLocked(bot.DatabaseID);
            }

            bool changed = false;
            if (row.Pausable != effective)
            {
                row.Pausable = effective;
                row.PausableSinceUtc = effective ? DateTime.UtcNow.ToString("O") : string.Empty;
                changed = true;
            }
            if (row.InGroup != inGroup)
            {
                row.InGroup = inGroup;
                changed = true;
            }
            Pausable[bot.DatabaseID] = (effective, inGroup);
            if (!changed) return;
            row.Dirty = true;
            GameServer.Database.SaveObject(row);
        }
    }

    public static void OnBotEnteredWorld(GameBot bot)
    {
        if (bot == null || bot.DatabaseID <= 0) return;
        DateTime now = DateTime.UtcNow;
        lock (AutonomousBotStatusPersistence.DatabaseWriteLock)
        {
            OfflineBotParkingRecord row = Find(bot.DatabaseID);
            if (row == null) return;
            row.Effective = ActiveState;
            row.EffectiveUtc = now.ToString("O");
            row.ResumedUtc = now.ToString("O");
            row.Pausable = false;
            row.PausableSinceUtc = string.Empty;
            row.InGroup = false;
            row.LastError = string.Empty;
            row.Dirty = true;
            GameServer.Database.SaveObject(row);
            Pausable.TryRemove(bot.DatabaseID, out _);
            Log.Info($"AUTONOMOUS_BOT_RESUMED bot=\"{bot.Name}\" id={bot.DatabaseID}");
        }
    }

    public static void OnBotLeftWorld(GameBot bot)
    {
        if (bot == null || bot.DatabaseID <= 0) return;
        Pausable.TryRemove(bot.DatabaseID, out _);
        lock (AutonomousBotStatusPersistence.DatabaseWriteLock)
        {
            OfflineBotParkingRecord row = Find(bot.DatabaseID);
            if (row == null || (!row.Pausable && !row.InGroup && string.IsNullOrEmpty(row.PausableSinceUtc))) return;
            row.Pausable = false;
            row.InGroup = false;
            row.PausableSinceUtc = string.Empty;
            row.Dirty = true;
            GameServer.Database.SaveObject(row);
        }
    }

    public static void Park(long botId)
    {
        if (botId <= 0) throw new ArgumentOutOfRangeException(nameof(botId));
        DateTime now = DateTime.UtcNow;
        if (!AutonomousBotRegistry.TryGet(botId, out GameBot bot) || bot == null)
        {
            MarkParked(botId, now, "The bot was already offline");
            return;
        }

        bool townIdle = AutonomousObjectiveAssignments.IsIntentionalTownIdle(bot.PersistentRecord, now);
        if (!CanPark(bot.ObjectState == GameObject.eObjectState.Active, bot.IsAlive, bot.InCombat, bot.Group != null,
                BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID), townIdle))
            throw new InvalidOperationException("The bot is not in a safe town-idle pause.");

        if (!bot.RemoveFromWorld())
            throw new InvalidOperationException("The bot could not leave the world.");
        AutonomousBotStatusPersistence.Forget(botId);
        MarkParked(botId, now, string.Empty);
        Log.Info($"AUTONOMOUS_BOT_PARKED bot=\"{bot.Name}\" id={botId}");
    }

    public static void Resume(long botId)
    {
        if (botId <= 0) throw new ArgumentOutOfRangeException(nameof(botId));
        DateTime now = DateTime.UtcNow;
        lock (AutonomousBotStatusPersistence.DatabaseWriteLock)
        {
            OfflineBotParkingRecord row = GetOrCreateLocked(botId);
            row.Desired = ActiveState;
            row.DesiredUtc = now.ToString("O");
            row.DesiredReason = "Resume";
            row.Effective = AutonomousBotRegistry.Contains(botId) ? ActiveState : PendingState;
            row.EffectiveUtc = now.ToString("O");
            row.Pausable = false;
            row.PausableSinceUtc = string.Empty;
            row.InGroup = false;
            row.LastError = string.Empty;
            row.Dirty = true;
            GameServer.Database.SaveObject(row);
            Pausable.TryRemove(botId, out _);
        }
        Log.Info($"AUTONOMOUS_BOT_RESUME_QUEUED id={botId}");
    }

    public static void Forget(long botId)
    {
        try
        {
            Pausable.TryRemove(botId, out _);
            OfflineBotParkingRecord row = Find(botId);
            if (row == null) return;
            lock (AutonomousBotStatusPersistence.DatabaseWriteLock)
            {
                row.AllowDelete = true;
                GameServer.Database.DeleteObject(row);
            }
        }
        catch (Exception exception)
        {
            Log.Error($"Could not remove the parking state of bot {botId}", exception);
        }
    }

    /// <summary>
    /// Called once at server start: a desired parked bot stays parked; every other row becomes
    /// pending and the normal login ramp will spawn it. Pausable flags never survive a restart.
    /// </summary>
    public static void ResetOnServerStart()
    {
        try
        {
            Pausable.Clear();
            OfflineBotParkingRecord[] rows = DOLDB<OfflineBotParkingRecord>
                .SelectObjects(DB.Column("BotId").IsGreaterThan(0L))
                .ToArray();
            if (rows.Length == 0) return;
            DateTime now = DateTime.UtcNow;
            foreach (OfflineBotParkingRecord row in rows)
            {
                row.Effective = string.Equals(row.Desired, ParkedState, StringComparison.OrdinalIgnoreCase)
                    ? ParkedState : PendingState;
                row.EffectiveUtc = now.ToString("O");
                row.Pausable = false;
                row.PausableSinceUtc = string.Empty;
                row.InGroup = false;
                row.LastError = string.Empty;
                row.Dirty = true;
            }
            lock (AutonomousBotStatusPersistence.DatabaseWriteLock)
                GameServer.Database.SaveObject(rows.Cast<DataObject>());
        }
        catch (Exception exception)
        {
            Log.Error("Could not reconcile autonomous bot parking on startup", exception);
        }
    }

    private static void MarkParked(long botId, DateTime now, string error)
    {
        lock (AutonomousBotStatusPersistence.DatabaseWriteLock)
        {
            OfflineBotParkingRecord row = GetOrCreateLocked(botId);
            row.Desired = ParkedState;
            row.DesiredUtc = now.ToString("O");
            row.DesiredReason = "Park";
            row.Effective = ParkedState;
            row.EffectiveUtc = now.ToString("O");
            row.Pausable = false;
            row.PausableSinceUtc = string.Empty;
            row.InGroup = false;
            row.LastError = error;
            row.Dirty = true;
            GameServer.Database.SaveObject(row);
            Pausable.TryRemove(botId, out _);
        }
    }

    private static OfflineBotParkingRecord Find(long botId) =>
        DOLDB<OfflineBotParkingRecord>.SelectObject(DB.Column("BotId").IsEqualTo(botId));

    private static OfflineBotParkingRecord GetOrCreateLocked(long botId)
    {
        OfflineBotParkingRecord row = Find(botId);
        if (row != null) return row;
        DateTime now = DateTime.UtcNow;
        row = new OfflineBotParkingRecord
        {
            BotId = botId,
            Desired = ActiveState,
            DesiredUtc = now.ToString("O"),
            DesiredReason = "Created by the server",
            Effective = ActiveState,
            EffectiveUtc = now.ToString("O"),
            Pausable = false,
            InGroup = false,
        };
        GameServer.Database.AddObject(row);
        return row;
    }
}

[DataTable(TableName = "offline_bot_parking")]
public sealed class OfflineBotParkingRecord : DataObject
{
    [PrimaryKey(AutoIncrement = true)] public long Id { get; set; }
    [DataElement(AllowDbNull = false, Unique = true, Index = true)] public long BotId { get; set; }
    [DataElement(AllowDbNull = false, Index = true)] public string Desired { get; set; } = "active";
    [DataElement(AllowDbNull = true)] public string DesiredUtc { get; set; } = string.Empty;
    [DataElement(AllowDbNull = true)] public string DesiredReason { get; set; } = string.Empty;
    [DataElement(AllowDbNull = false)] public string Effective { get; set; } = "active";
    [DataElement(AllowDbNull = true)] public string EffectiveUtc { get; set; } = string.Empty;
    [DataElement(AllowDbNull = false)] public bool Pausable { get; set; }
    [DataElement(AllowDbNull = true)] public string PausableSinceUtc { get; set; } = string.Empty;
    [DataElement(AllowDbNull = false)] public bool InGroup { get; set; }
    [DataElement(AllowDbNull = true)] public string ResumedUtc { get; set; } = string.Empty;
    [DataElement(AllowDbNull = true)] public string LastError { get; set; } = string.Empty;
}
