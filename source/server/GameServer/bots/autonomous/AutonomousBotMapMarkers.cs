using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.Events;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// Publishes persistent autonomous bots through the client's scalable map-marker
/// channel, in the player's own zone or interior region, for every realm. The
/// marker ID carries the bot's realm in its high nibble (0x9 Albion, 0xA Midgard,
/// 0xB Hibernia) so a patched client can colour it. Two reserved nibbles mark the
/// crowns: 0xC is the gold High King and 0xD the silver King. Crowns are sent for
/// all three realms regardless of bot_map_allied and bot_map_enemy. An unpatched
/// client shows every unknown ID as the usual yellow dot. It never alters group
/// membership.
/// </summary>
public static class AutonomousBotMapMarkers
{
    private const uint BotMarkerNamespace = 0x80000000;
    private const uint HighKingCrownMarker = 0xC0000000;
    private const uint KingCrownMarker = 0xD0000000;
    private const int BotRealmShift = 28;
    private const uint BotDatabaseIdMask = 0x0FFFFFFF;
    private const long BotDatabaseIdLimit = 0x10000000L;
    private const int PollMilliseconds = 4000;
    private static readonly eRealm[] CrownRealms = [eRealm.Albion, eRealm.Midgard, eRealm.Hibernia];
    private const int MinimumMovementBeforeUpdate = 192;
    private const int InteriorRefreshMilliseconds = 12000;

    /// <summary>Send allied autonomous bots beyond the player and the player's group.</summary>
    [ServerProperties.ServerProperty("autonomous", "bot_map_allied",
        "Send allied autonomous bots on the minimap and realm map, beyond the player and the player's group.", true)]
    public static bool SendAlliedBots = true;

    /// <summary>Send enemy autonomous bots; the marker ID carries their realm.</summary>
    [ServerProperties.ServerProperty("autonomous", "bot_map_enemy",
        "Send enemy autonomous bots on the minimap and realm map. Their marker ID carries the bot's realm.", false)]
    public static bool SendEnemyBots;

    private static readonly Logger Log = LoggerManager.Create(typeof(AutonomousBotMapMarkers));
    private static readonly ConcurrentDictionary<GamePlayer, Dictionary<uint, MarkerState>> VisibleByPlayer = new();
    private static Timer _timer;
    private static int _polling;
    private static bool _databaseIdsChecked;

    private readonly record struct MarkerState(ushort Region, int X, int Y, int Z, long SentAtTick);

    public static ushort ClientMapRegion(ushort actualRegionId, ushort regionSkin) =>
        regionSkin != 0 ? regionSkin : actualRegionId;

    public readonly record struct ClientMapPosition(ushort MapId, int X, int Y, int Z);

    /// <summary>
    /// Minotaur-relic map packets always use the actor's actual region and
    /// region/global coordinates. They are not ordinary object-create packets:
    /// converting interiors to ZoneSkinID and zone-local X/Y displaces markers.
    /// Client 1.127 also needs tools/patch_bot_map_client.py: its stock zone
    /// lookup omits the map crop origin when checking cropped-map bounds.
    /// Preserve Z so the client's unchanged area selector handles each floor.
    /// </summary>
    public static ClientMapPosition ResolveClientMapPosition(
        bool interior,
        ushort actualRegionId,
        ushort regionSkin,
        ushort zoneSkinId,
        int zoneXOffset,
        int zoneYOffset,
        int x,
        int y,
        int z)
    {
        return new ClientMapPosition(actualRegionId, x, y, z);
    }

    [GameServerStartedEvent]
    public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
    {
        _databaseIdsChecked = false;
        _timer?.Dispose();
        _timer = new Timer(Poll, null, PollMilliseconds, PollMilliseconds);
    }

    [GameServerStoppedEvent]
    public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
    {
        _timer?.Dispose();
        _timer = null;
        _databaseIdsChecked = false;
        VisibleByPlayer.Clear();
    }

    internal static bool IsVisibleTo(GamePlayer player, GameBot bot) =>
        player != null && bot != null &&
        IsVisibleTo(
            player.ObjectState == GameObject.eObjectState.Active,
            bot.ObjectState == GameObject.eObjectState.Active,
            bot.IsAutonomousWorldBot,
            bot.IsTemporaryGroupHelper,
            (int)bot.Realm,
            IsInteriorMap(player),
            player.CurrentRegionID,
            bot.CurrentRegionID,
            (int?)player.CurrentZone?.ID,
            (int?)bot.CurrentZone?.ID);

    /// <summary>The same zone outdoors or the same interior region; the viewer never sees their own crown.</summary>
    internal static bool IsVisibleTo(GamePlayer player, GamePlayer highKing) =>
        player != null && highKing != null && !ReferenceEquals(player, highKing) &&
        IsVisibleToPlayer(
            player.ObjectState == GameObject.eObjectState.Active,
            highKing.ObjectState == GameObject.eObjectState.Active,
            (int)highKing.Realm,
            IsInteriorMap(player),
            player.CurrentRegionID,
            highKing.CurrentRegionID,
            (int?)player.CurrentZone?.ID,
            (int?)highKing.CurrentZone?.ID);

    /// <summary>
    /// The pure visibility rule: both actors active, a persistent autonomous bot
    /// (never a temporary group helper) of Albion, Midgard or Hibernia, in the same
    /// zone outdoors or the same interior region. The player's realm is not part of
    /// the rule: hostile dots are filtered by the two send settings.
    /// </summary>
    public static bool IsVisibleTo(
        bool playerActive,
        bool botActive,
        bool autonomous,
        bool temporaryGroupHelper,
        int botRealm,
        bool interior,
        ushort playerRegion,
        ushort botRegion,
        int? playerZone,
        int? botZone)
    {
        if (!playerActive || !botActive || !autonomous || temporaryGroupHelper ||
            botRealm is < 1 or > 3)
        {
            return false;
        }

        return SharesMapArea(interior, playerRegion, botRegion, playerZone, botZone);
    }

    public static bool IsVisibleToPlayer(
        bool playerActive,
        bool targetActive,
        int targetRealm,
        bool interior,
        ushort playerRegion,
        ushort targetRegion,
        int? playerZone,
        int? targetZone)
    {
        if (!playerActive || !targetActive || targetRealm is < 1 or > 3)
            return false;

        return SharesMapArea(interior, playerRegion, targetRegion, playerZone, targetZone);
    }

    /// <summary>
    /// Capital and dungeon regions can expose different/null Zone objects at room boundaries
    /// even though both actors are on the same interior map. Outdoors retain the intentionally
    /// narrow same-zone visibility; zone 0 (Camelot Hills) is a real zone, so null and 0 must
    /// stay distinct.
    /// </summary>
    public static bool SharesMapArea(
        bool interior,
        ushort playerRegion,
        ushort targetRegion,
        int? playerZone,
        int? targetZone) =>
        interior
            ? playerRegion == targetRegion
            : playerZone.HasValue && targetZone.HasValue && playerZone == targetZone;

    private static bool IsInteriorMap(GameLiving living) =>
        living?.CurrentRegion?.IsCapitalCity == true ||
        living?.CurrentRegion?.IsDungeon == true ||
        living?.CurrentZone?.IsDungeon == true;

    public static bool ShouldRefreshStationaryInterior(bool interior, long elapsedMilliseconds) =>
        interior && elapsedMilliseconds >= InteriorRefreshMilliseconds;

    /// <summary>
    /// The marker ID of every autonomous bot: bit 31 (the client's .botmap channel)
    /// plus the bot's realm in the high nibble (0x9 Albion, 0xA Midgard, 0xB Hibernia)
    /// plus the low 28 bits of DatabaseID.
    /// </summary>
    public static uint MarkerId(int botRealm, long databaseId)
    {
        if (botRealm is < 1 or > 3)
            throw new ArgumentOutOfRangeException(nameof(botRealm), "Only Albion, Midgard and Hibernia have map markers.");

        return BotMarkerNamespace | ((uint)botRealm << BotRealmShift) | ((uint)databaseId & BotDatabaseIdMask);
    }

    private static uint MarkerId(GameBot bot) => MarkerId((int)bot.Realm, bot.DatabaseID);

    /// <summary>
    /// Pure crown marker ID: 0xC0000000 marks the gold High King, 0xD0000000 the silver King;
    /// the low 28 bits carry the stable character id (player ObjectID or bot DatabaseID).
    /// </summary>
    public static uint CrownMarkerId(bool highKing, long id) =>
        (highKing ? HighKingCrownMarker : KingCrownMarker) | ((uint)id & BotDatabaseIdMask);

    /// <summary>Allied and enemy dots are controlled separately; the default is allies on, enemies off.</summary>
    public static bool ShouldSendMarkers(int playerRealm, int botRealm, bool alliedBots, bool enemyBots) =>
        botRealm == playerRealm ? alliedBots : enemyBots;

    /// <summary>Crowns bypass bot_map_allied and bot_map_enemy; every other marker keeps its settings.</summary>
    public static bool ShouldSendMarker(bool crown, int playerRealm, int targetRealm, bool alliedBots, bool enemyBots) =>
        crown || ShouldSendMarkers(playerRealm, targetRealm, alliedBots, enemyBots);

    /// <summary>A King always shows the crown instead of the normal bot dot, never both.</summary>
    public static bool ShouldSendNormalBotMarker(bool isKing, int playerRealm, int botRealm,
        bool alliedBots, bool enemyBots) =>
        !isKing && ShouldSendMarkers(playerRealm, botRealm, alliedBots, enemyBots);

    /// <summary>The viewing player never receives their own High King crown.</summary>
    public static bool ShouldShowHighKingCrown(bool viewerIsHighKing, bool visible) =>
        !viewerIsHighKing && visible;

    private static bool HasUsableDatabaseId(GameBot bot) =>
        bot != null && bot.DatabaseID >= 0 && bot.DatabaseID < BotDatabaseIdLimit;

    private static void CheckDatabaseIds(GameBot[] bots)
    {
        if (_databaseIdsChecked || bots.Length == 0)
            return;

        _databaseIdsChecked = true;
        GameBot[] overflow = bots.Where(bot => bot != null && !HasUsableDatabaseId(bot)).ToArray();
        if (overflow.Length == 0)
            return;

        Log.Error($"AUTONOMOUS_BOT_MAP_MARKER_ID_OVERFLOW count={overflow.Length} " +
                  $"maxDatabaseId={overflow.Max(bot => bot.DatabaseID)} limit={BotDatabaseIdLimit}; those markers are skipped.");
    }

    private static void Poll(object state)
    {
        if (Interlocked.Exchange(ref _polling, 1) != 0)
            return;

        try
        {
            GamePlayer[] players = ClientService.Instance.GetPlayers()
                .Where(player => player?.ObjectState == GameObject.eObjectState.Active)
                .ToArray();
            GameBot[] bots = AutonomousBotRegistry.Snapshot();
            RealmCrownView crowns = RealmCrownTracker.Current;
            CheckDatabaseIds(bots);
            HashSet<GamePlayer> activePlayers = players.ToHashSet();

            foreach (GamePlayer stalePlayer in VisibleByPlayer.Keys.Where(player => !activePlayers.Contains(player)))
                VisibleByPlayer.TryRemove(stalePlayer, out _);

            foreach (GamePlayer player in players)
                UpdatePlayer(player, bots, crowns);
        }
        catch (Exception ex)
        {
            Log.Error("Unable to publish autonomous bot map markers.", ex);
        }
        finally
        {
            Volatile.Write(ref _polling, 0);
        }
    }

    private static void UpdatePlayer(GamePlayer player, GameBot[] bots, RealmCrownView crowns)
    {
        Dictionary<uint, MarkerState> previous = VisibleByPlayer.GetOrAdd(player, _ => new Dictionary<uint, MarkerState>());
        GameBot[] visibleBots = bots
            .Where(bot => HasUsableDatabaseId(bot) &&
                          IsVisibleTo(player, bot) &&
                          ShouldSendNormalBotMarker(crowns.IsKing(bot), (int)player.Realm, (int)bot.Realm,
                              SendAlliedBots, SendEnemyBots))
            .ToArray();
        long now = GameLoop.GameLoopTime;
        bool interior = IsInteriorMap(player);
        Dictionary<uint, MarkerState> desired = new(visibleBots.Length + CrownRealms.Length * 2);

        foreach (GameBot bot in visibleBots)
            desired[MarkerId(bot)] = MarkerFor(bot, interior, now);

        foreach (eRealm realm in CrownRealms)
        {
            GameBot king = crowns.King(realm);
            if (king != null && HasUsableDatabaseId(king) &&
                AutonomousBotRegistry.Contains(king.DatabaseID) &&
                IsVisibleTo(player, king) &&
                ShouldSendMarker(true, (int)player.Realm, (int)king.Realm, SendAlliedBots, SendEnemyBots))
                desired[CrownMarkerId(false, king.DatabaseID)] = MarkerFor(king, interior, now);

            GamePlayer highKing = crowns.HighKing(realm);
            if (highKing != null &&
                ShouldShowHighKingCrown(ReferenceEquals(player, highKing), IsVisibleTo(player, highKing)) &&
                ShouldSendMarker(true, (int)player.Realm, (int)highKing.Realm, SendAlliedBots, SendEnemyBots))
                desired[CrownMarkerId(true, highKing.ObjectID)] = MarkerFor(highKing, interior, now);
        }

        foreach (uint markerId in previous.Keys.Except(desired.Keys).ToArray())
            player.Out.SendMinotaurRelicMapRemove(markerId);

        Dictionary<uint, MarkerState> current = new(desired.Count);
        foreach (KeyValuePair<uint, MarkerState> entry in desired)
        {
            uint markerId = entry.Key;
            MarkerState marker = entry.Value;
            bool send = !previous.TryGetValue(markerId, out MarkerState old) ||
                        NeedsUpdate(old, marker) ||
                        ShouldRefreshStationaryInterior(interior, now - old.SentAtTick);
            if (send)
                player.Out.SendMinotaurRelicMapUpdate(markerId, marker.Region, marker.X, marker.Y, marker.Z);
            current[markerId] = send ? marker : old;
        }

        VisibleByPlayer[player] = current;
    }

    private static MarkerState MarkerFor(GameLiving living, bool interior, long now)
    {
        Zone zone = living.CurrentZone;
        ClientMapPosition mapPosition = ResolveClientMapPosition(
            interior,
            living.CurrentRegionID,
            living.CurrentRegion?.Skin ?? 0,
            zone?.ZoneSkinID ?? 0,
            zone?.XOffset ?? 0,
            zone?.YOffset ?? 0,
            living.X,
            living.Y,
            living.Z);
        return new MarkerState(mapPosition.MapId, mapPosition.X, mapPosition.Y, mapPosition.Z, now);
    }

    private static bool NeedsUpdate(MarkerState old, MarkerState current)
    {
        // A vertical floor transition can have identical X/Y. Send its new Z
        // immediately at the next poll instead of waiting for interior refresh.
        if (old.Region != current.Region || HasChangedFloorHeight(old.Z, current.Z))
            return true;

        long dx = old.X - (long)current.X;
        long dy = old.Y - (long)current.Y;
        long threshold = MinimumMovementBeforeUpdate;
        return dx * dx + dy * dy >= threshold * threshold;
    }

    public static bool HasChangedFloorHeight(int previousZ, int currentZ) => previousZ != currentZ;
}
