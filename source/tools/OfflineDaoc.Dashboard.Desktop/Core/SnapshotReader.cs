using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.Text.Json;
using DOL.GS;
using OfflineDaoc.Launcher;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// Reads the world the way the launcher does. The roster comes from the world database; for a running
/// server it is overlaid with a live snapshot the server writes on request (<c>bot-world.request</c>), which
/// is the only authority on who is online and what each bot is doing right now.
/// </summary>
internal sealed class SnapshotReader
{
    public const int LiveBotSnapshotMaxAgeMilliseconds = 20_000;
    public const int LiveBotSnapshotWaitMilliseconds = 3_000;

    private readonly Install _install;
    private readonly ServerControl _server;
    private DateTime? _keepRelicResetUtc;

    public SnapshotReader(Install install, ServerControl server)
    {
        _install = install;
        _server = server;
    }

    /// <summary>After a keeps-and-relics reset every older rvr-world.json is ignored.</summary>
    public void NoteKeepRelicReset(DateTime resetUtc) => _keepRelicResetUtc = resetUtc;

    /* ---------------- roster ---------------- */

    public DashboardSnapshot ReadDashboard()
    {
        if (!File.Exists(_install.Database)) return new DashboardSnapshot("Not configured", [], [], 0, 0, null, 1, 1);
        var bots = new List<BotRow>();
        var mapPoints = new List<MapPoint>();
        var (serverState, running, memoryMb) = _server.Probe();
        bool serverProcessPresent = serverState != "Stopped";
        LiveBotSnapshot? liveSnapshot = running ? RequestLiveBotSnapshot() : null;
        bool liveSnapshotIsAuthoritative = IsLiveBotSnapshotFresh(liveSnapshot, DateTime.UtcNow);
        Dictionary<long, LiveBotStatus> liveBots = liveSnapshotIsAuthoritative
            ? liveSnapshot!.Bots.ToDictionary(bot => bot.BotId)
            : [];
        BotAiDelayReport? botAiDelay = running
            ? BotAiDelayReport.Read(Path.Combine(_install.ServerDirectory, BotAiDelayReport.FileName), DateTime.UtcNow)
            : null;

        using var connection = Sql.OpenReadOnly(_install.Database);
        Dictionary<long, ParkingStateRow> parking = ReadParking(connection);
        double playerXpRate = Sql.ReadServerRate(connection, "xp_rate", 1);
        double botXpRate = Sql.ReadServerRate(connection, "bot_xp_rate", 1);
        double botRr3RpRate = Math.Clamp(Sql.ReadServerRateAllowZero(connection, "bot_rr3_rp_rate", 0.25), 0, 1);
        int loginMinimumLevel = (int)Sql.ReadServerRate(connection, "login_minimum_level", 1);
        int loginMaximumLevel = (int)Sql.ReadServerRate(connection, "login_maximum_level", 0);
        int startupRampMinutes = Sql.ReadServerInteger(connection, "startup_ramp_minutes", 15);
        bool populationEnabled = Sql.ReadServerBoolean(connection, "population_enabled", false);
        using (var command = connection.CreateCommand())
        {
            bool hasObjectiveColumns = Sql.ColumnExists(connection, "offline_world_bots", "ObjectiveKind") &&
                                       Sql.ColumnExists(connection, "offline_world_bots", "ObjectiveAssignmentId") &&
                                       Sql.ColumnExists(connection, "offline_world_bots", "ObjectiveAssignedUtc") &&
                                       Sql.ColumnExists(connection, "offline_world_bots", "ObjectivePhase");
            string objectiveColumns = hasObjectiveColumns
                ? "ObjectiveKind, ObjectiveAssignmentId, ObjectiveAssignedUtc, ObjectivePhase"
                : "'' AS ObjectiveKind, '' AS ObjectiveAssignmentId, '' AS ObjectiveAssignedUtc, '' AS ObjectivePhase";
            objectiveColumns += Sql.ColumnExists(connection, "offline_world_bots", "ObjectiveExpiresUtc")
                ? ", COALESCE(ObjectiveExpiresUtc, '')" : ", '' AS ObjectiveExpiresUtc";
            command.CommandText = $"SELECT BotId, Name, Realm, RaceName, Gender, ClassName, Level, COALESCE(ZoneName, '—'), Activity, CurrentGoal, TargetName, TravelDestination, ObjectiveProgress, IsOnline, IsRetired, COALESCE(ItineraryJson, ''), {objectiveColumns} FROM offline_world_bots ORDER BY Realm, Level DESC, Name";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                long botId = reader.GetInt64(0);
                bool hasLiveStatus = liveBots.TryGetValue(botId, out LiveBotStatus? live);
                bool isOnline = running && (liveSnapshotIsAuthoritative ? hasLiveStatus : reader.GetBoolean(13));
                bool deletionQueued = reader.GetBoolean(14);
                int level = hasLiveStatus ? live!.Level : reader.GetInt32(6);
                string zoneName = hasLiveStatus ? live!.ZoneName : reader.GetString(7);
                string rawActivity = hasLiveStatus ? live!.Activity : reader.GetString(8);
                string currentGoal = hasLiveStatus ? live!.CurrentGoal : reader.GetString(9);
                string targetName = hasLiveStatus ? live!.TargetName : reader.GetString(10);
                string destination = hasLiveStatus ? live!.TravelDestination : reader.GetString(11);
                string progress = hasLiveStatus ? live!.ObjectiveProgress : reader.GetString(12);
                string itinerary = hasLiveStatus ? live!.ItineraryJson : reader.GetString(15);
                string objectiveKind = hasLiveStatus ? live!.ObjectiveKind : reader.GetString(16);
                string assignmentId = hasLiveStatus ? live!.ObjectiveAssignmentId : reader.GetString(17);
                string assignedUtc = hasLiveStatus ? live!.ObjectiveAssignedUtc : reader.GetString(18);
                string objectivePhase = hasLiveStatus ? live!.ObjectivePhase : reader.GetString(19);
                string objectiveExpiresUtc = hasLiveStatus ? live!.ObjectiveExpiresUtc : reader.GetString(20);
                string activity = deletionQueued
                    ? running || serverProcessPresent
                        ? "Deletion requested — waiting for safe server removal"
                        : "Deletion pending — Delete is available while the server is stopped"
                    : Text.FormatBotActivity(rawActivity, currentGoal, targetName, destination, progress, isOnline);
                GroupMetadata? group = isOnline ? ParseGroupMetadata(itinerary) : null;
                parking.TryGetValue(botId, out ParkingStateRow? parkingState);
                bots.Add(new BotRow(botId, reader.GetString(1), Text.RealmName(reader.GetInt32(2)), reader.GetString(3),
                    Text.GenderName(reader.GetInt32(4)), reader.GetString(5), level, zoneName, activity, isOnline, true, deletionQueued,
                    group?.GroupId ?? string.Empty, group?.Phase ?? string.Empty, group?.SharedGoal ?? string.Empty, group?.Status ?? string.Empty,
                    objectiveKind, assignmentId, assignedUtc, objectivePhase)
                {
                    ObjectiveExpiresUtc = objectiveExpiresUtc,
                    HasGroupTaskClock = group?.HasTaskClock == true,
                    TaskTimerPaused = group?.TaskTimerPaused == true,
                    TaskRemainingMilliseconds = group?.TaskRemainingMilliseconds ?? 0,
                    GroupTaskExpiresUtc = group?.TaskExpiresUtc ?? string.Empty,
                    MeetUpDeadlineUtc = group?.MeetUpDeadlineUtc ?? string.Empty,
                    GroupLeaderName = group?.LeaderName ?? string.Empty,
                    GroupRendezvousName = group?.RendezvousName ?? string.Empty,
                    GroupPullerName = group?.PullerName ?? string.Empty,
                    GroupRole = group?.MemberRole ?? string.Empty,
                    ParkingDesired = parkingState?.Desired ?? "active",
                    ParkingEffective = parkingState?.Effective ?? "active",
                    ParkingPausable = parkingState?.Pausable == true,
                    ParkingInGroup = parkingState?.InGroup == true,
                    ParkingDesiredUtc = parkingState?.DesiredUtc ?? string.Empty,
                    ParkingEffectiveUtc = parkingState?.EffectiveUtc ?? string.Empty,
                    ParkingResumedUtc = parkingState?.ResumedUtc ?? string.Empty,
                    ParkingReason = parkingState?.Reason ?? string.Empty,
                });
                if (isOnline && hasLiveStatus && live!.RegionId > 0)
                    mapPoints.Add(new MapPoint("bot", reader.GetString(1), Text.RealmName(reader.GetInt32(2)), reader.GetString(5), level,
                        live.IsAlive, live.RegionId, live.X, live.Y));
            }
        }
        if (liveSnapshotIsAuthoritative && liveSnapshot!.Players != null)
            foreach (LivePlayerStatus player in liveSnapshot.Players)
                mapPoints.Add(new MapPoint("player", player.Name, Text.RealmName(player.Realm), player.ClassName, player.Level,
                    player.IsAlive, player.RegionId, player.X, player.Y));

        if (Sql.TableExists(connection, "bot_profiles"))
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Name, ClassId, Level, IsActive FROM bot_profiles ORDER BY Name";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                int classId = reader.GetInt32(1);
                var classInfo = Text.ClassInfo(classId);
                bots.Add(new BotRow(null, reader.GetString(0), classInfo.Realm, "—", "—", classInfo.Name, reader.GetInt32(2),
                    "With owner", "Companion", running && reader.GetBoolean(3), false, false, string.Empty, string.Empty,
                    string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty));
            }
        }

        int active = bots.Count(bot => bot.IsOnline);
        List<GroupRow> groups = bots
            .Where(bot => bot.IsOnline && !bot.DeletionQueued && bot.GroupId.Length > 0)
            .GroupBy(bot => bot.GroupId, StringComparer.Ordinal)
            .Select(group =>
            {
                List<BotRow> members = group.ToList();
                // Status writes are deliberately asynchronous. During the tiny boundary after a leader
                // leaves, prefer a row whose published leader is actually present. Never advertise an
                // absent bot as the active leader while the server elects and republishes.
                BotRow first = members.First();
                BotRow? coherent = members.FirstOrDefault(member => members.Any(candidate =>
                    candidate.Name.Equals(member.GroupLeaderName, StringComparison.OrdinalIgnoreCase)));
                BotRow source = coherent ?? first;
                string leader = coherent != null ? source.GroupLeaderName : "Re-electing…";
                return new GroupRow(group.Key, source.Realm, source.GroupPhase, source.GroupGoal, source.GroupStatus,
                    leader, source.GroupRendezvousName, source.GroupPullerName, members);
            })
            // The server dissolves these immediately; avoid flashing stale one-member metadata during
            // the asynchronous snapshot boundary.
            .Where(group => group.Members.Count >= 2)
            .ToList();

        bool makeMeGm = false;
        if (Sql.TableExists(connection, "offline_local_options"))
        {
            using var gm = connection.CreateCommand();
            gm.CommandText = "SELECT Value FROM offline_local_options WHERE Key='MakeMeGM'";
            makeMeGm = string.Equals(gm.ExecuteScalar()?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        }

        List<KeepRow> keeps = ReadKeeps(connection);
        List<LeaderRow> leaders = ReadRealmPointLeaders(connection);
        List<WantedRow> wanted = ReadWanted(connection, liveSnapshot);
        List<StreakRecordRow> streakRecords = ReadStreakRecords(connection, liveSnapshot);
        List<RulerRow> rulers = liveSnapshotIsAuthoritative && liveSnapshot!.Rulers != null
            ? liveSnapshot.Rulers.Select(ruler => new RulerRow(ruler.Realm, ruler.Role, ruler.Name, ruler.Kind,
                ruler.ClassName, ruler.Level, ruler.ZoneName, ruler.RealmPoints, ruler.AppointedUtc)).ToList()
            : [];
        bool rvrAnnouncements = Sql.ReadSwitch(connection, "rvr_battleground_announcements");
        bool pveAnnouncements = Sql.ReadSwitch(connection, "pve_realm_event_announcements");
        bool sendAlliedBots = Sql.ReadServerBoolean(connection, "bot_map_allied", true);
        bool sendEnemyBots = Sql.ReadServerBoolean(connection, "bot_map_enemy", false);
        int clientVisibilityDistance = Math.Clamp(Sql.ReadServerInteger(connection, "client_visibility_distance", 6000), 6000, 12000);
        return new DashboardSnapshot(serverState, bots, groups, active, memoryMb, botAiDelay, playerXpRate, botXpRate, makeMeGm,
            ReadRvrWorld(), rvrAnnouncements, pveAnnouncements, loginMinimumLevel, loginMaximumLevel, startupRampMinutes, populationEnabled, keeps, leaders,
            Sql.ReadFlag(connection, "auto_face"),
            Sql.ReadServerRate(connection, "mana_regen_amount_modifier", 1),
            Sql.ReadServerRate(connection, "endurance_regen_amount_modifier", 1), mapPoints, wanted, streakRecords,
            Sql.ReadServerBoolean(connection, "fairplay_mode", true), sendAlliedBots, sendEnemyBots, clientVisibilityDistance,
            Sql.ReadServerBoolean(connection, "yule_helmets", false), rulers, botRr3RpRate,
            Sql.ReadServerInteger(connection, "relic_raid_attackers", 80), Sql.ReadServerInteger(connection, "relic_raid_defenders", 32),
            Sql.ReadServerInteger(connection, "relic_raid_third_realm", 0));
    }

    /// <summary>The dashboard-owned desired state joined with the server-owned effective/pausable flags.</summary>
    private static Dictionary<long, ParkingStateRow> ReadParking(SQLiteConnection connection)
    {
        var parking = new Dictionary<long, ParkingStateRow>();
        if (!Sql.TableExists(connection, "offline_bot_parking")) return parking;
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT BotId, COALESCE(Desired,'active'), COALESCE(Effective,'active'), " +
                              "COALESCE(Pausable,0), COALESCE(InGroup,0), COALESCE(DesiredUtc,''), " +
                              "COALESCE(EffectiveUtc,''), COALESCE(ResumedUtc,''), COALESCE(DesiredReason,'') " +
                              "FROM offline_bot_parking";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            parking[reader.GetInt64(0)] = new ParkingStateRow(
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt64(3) != 0,
                reader.GetInt64(4) != 0,
                reader.GetString(5),
                reader.GetString(6),
                reader.GetString(7),
                reader.GetString(8));
        }

        return parking;
    }

    /* ---------------- frontiers: keeps and realm points ---------------- */

    /// <summary>The keeps a player or bot can reach, from the rows the server saves at each capture and claim: the three frontiers (regions 1, 100, 200) and the five
    /// battlegrounds (250 to 253 and Cathal Valley 165). Portal keeps never change hands, and the other regions with keeps (Killaloe, Braemar, Molvik, Leirvik) are closed.</summary>
    private static List<KeepRow> ReadKeeps(SQLiteConnection connection)
    {
        var keeps = new List<KeepRow>();
        if (!Sql.TableExists(connection, "Keep")) return keeps;
        bool hasRegions = Sql.TableExists(connection, "Regions");
        using var command = connection.CreateCommand();
        command.CommandText = $@"SELECT k.Name, k.Region, k.Realm, k.OriginalRealm, k.Level, COALESCE(k.ClaimedGuildName, ''),
                {(hasRegions ? "COALESCE(r.Description, '')" : "''")}
            FROM Keep k {(hasRegions ? "LEFT JOIN Regions r ON r.RegionID = k.Region" : string.Empty)}
            WHERE k.Name NOT LIKE '%Portal Keep'
              AND k.Region IN (1, 100, 200, 250, 251, 252, 253, 165)
            ORDER BY k.Name";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            int region = reader.GetInt32(1);
            string description = reader.GetString(6);
            // The three home regions are the realms' frontiers; the others are the battlegrounds and Cathal Valley.
            string location = region is 1 or 100 or 200 ? $"{description} frontier" : description.Length > 0 ? description : $"Region {region}";
            keeps.Add(new KeepRow(reader.GetString(0), location, KeepRealm(reader.GetInt32(2)), KeepRealm(reader.GetInt32(3)),
                reader.GetInt32(4), reader.GetString(5)));
        }

        return keeps;
    }

    private static string KeepRealm(int realm) => realm is >= 1 and <= 3 ? Text.RealmName(realm) : "Neutral";

    private const int RealmPointLeaderCount = 30;

    /// <summary>
    /// Owner 2026-11-20: the WANTED tab filters by realm, and each realm has its own top. From the candidates in order, the rows that are in
    /// the top <paramref name="size"/> of all realms or of their own realm, each with its rank in both (0 when it is outside that top).
    /// </summary>
    internal static List<TRow> RankedByRealm<TCandidate, TRow>(IEnumerable<TCandidate> ordered, Func<TCandidate, string> realmOf, int size,
        Func<TCandidate, int, int, TRow> make)
    {
        var inRealm = new Dictionary<string, int>(StringComparer.Ordinal);
        var rows = new List<TRow>();
        int overall = 0;
        foreach (TCandidate candidate in ordered)
        {
            overall++;
            string realm = realmOf(candidate);
            inRealm[realm] = inRealm.GetValueOrDefault(realm) + 1;
            if (overall <= size || inRealm[realm] <= size)
                rows.Add(make(candidate, overall <= size ? overall : 0, inRealm[realm] <= size ? inRealm[realm] : 0));
        }

        return rows;
    }

    /// <summary>The 30 gamebots with most realm points (owner 2026-11-20; players and retired bots left out), for the WANTED tab.</summary>
    private static List<LeaderRow> ReadRealmPointLeaders(SQLiteConnection connection)
    {
        var leaders = new List<LeaderRow>();
        if (!Sql.TableExists(connection, "offline_world_bots")) return leaders;
        using var command = connection.CreateCommand();
        // The top of each realm too: the rows come in the order of the points and the first 30 of each realm are kept (90 rows at most).
        command.CommandText = "SELECT Name, Realm, ClassId, Level, RealmPoints FROM offline_world_bots WHERE IsRetired = 0 AND RealmPoints > 0 " +
                              "ORDER BY RealmPoints DESC, Name";
        using var reader = command.ExecuteReader();
        var candidates = new List<(string Name, string Realm, string ClassName, int Level, long Points)>();
        while (reader.Read())
            candidates.Add((reader.GetString(0), Text.RealmName(reader.GetInt32(1)), Text.ClassInfo(reader.GetInt32(2)).Name, reader.GetInt32(3),
                reader.GetInt64(4)));

        return RankedByRealm(candidates, candidate => candidate.Realm, RealmPointLeaderCount,
            (candidate, position, realmPosition) => new LeaderRow(position, candidate.Name, candidate.Realm, "Bot", candidate.ClassName,
                candidate.Level, Text.RealmRankName(Text.RealmLevelFor(candidate.Points)), candidate.Points, realmPosition));
    }

    private const int WantedListSize = 10;

    /// <summary>
    /// The ten most wanted: level 50 players and gamebots on a streak of at least <see cref="BountyHunt.StreakThatMakesWanted"/>
    /// deathblows since their last death, by what they are worth (a player who is offline stays on the list).
    /// </summary>
    private static List<WantedRow> ReadWanted(SQLiteConnection connection, LiveBotSnapshot? live)
    {
        var candidates = new List<(string Name, string Realm, string Kind, string ClassName, int Streak, long Value, string State, string Zone)>();
        if (Sql.TableExists(connection, "DOLCharacters") && Sql.ColumnExists(connection, "DOLCharacters", "KillStreak"))
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Name, Realm, Class, Level, KillStreak, Region FROM DOLCharacters WHERE Level = @level AND KillStreak >= @streak";
            command.Parameters.AddWithValue("@level", BountyHunt.RequiredLevel);
            command.Parameters.AddWithValue("@streak", BountyHunt.StreakThatMakesWanted);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                string name = reader.GetString(0);
                LivePlayerStatus? online = live?.Players?.FirstOrDefault(player => string.Equals(player.Name, name, StringComparison.OrdinalIgnoreCase));
                int region = online?.RegionId ?? reader.GetInt32(5);
                string zone = region switch { 1 => "Albion frontier", 100 => "Midgard frontier", 200 => "Hibernia frontier", _ => $"Region {region}" };
                int streak = reader.GetInt32(4);
                candidates.Add((name, Text.RealmName(reader.GetInt32(1)), "Player", Text.ClassInfo(reader.GetInt32(2)).Name, streak,
                    BountyHunt.ValueOf(reader.GetInt32(3), streak), online != null ? "Online" : "Offline", zone));
            }
        }

        if (Sql.TableExists(connection, "offline_world_bots") && Sql.ColumnExists(connection, "offline_world_bots", "KillStreak"))
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Name, Realm, ClassId, Level, KillStreak, IsOnline, COALESCE(ZoneName, '—') FROM offline_world_bots " +
                                  "WHERE IsRetired = 0 AND Level = @level AND KillStreak >= @streak";
            command.Parameters.AddWithValue("@level", BountyHunt.RequiredLevel);
            command.Parameters.AddWithValue("@streak", BountyHunt.StreakThatMakesWanted);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                int streak = reader.GetInt32(4);
                candidates.Add((reader.GetString(0), Text.RealmName(reader.GetInt32(1)), "Bot", Text.ClassInfo(reader.GetInt32(2)).Name, streak,
                    BountyHunt.ValueOf(reader.GetInt32(3), streak), reader.GetBoolean(5) ? "Online" : "Offline", reader.GetString(6)));
            }
        }

        return RankedByRealm(
            candidates.OrderByDescending(candidate => candidate.Value).ThenByDescending(candidate => candidate.Streak)
                .ThenBy(candidate => candidate.Name, StringComparer.OrdinalIgnoreCase),
            candidate => candidate.Realm, WantedListSize,
            (candidate, position, realmPosition) => new WantedRow(position, candidate.Name, candidate.Realm, candidate.Kind, candidate.ClassName,
                candidate.Streak, candidate.Value, candidate.State, candidate.Zone, realmPosition));
    }

    /// <summary>
    /// The ten longest streaks ever reached by a player or a gamebot (a retired bot stays), the one who got there first first on a tie.
    /// </summary>
    private static List<StreakRecordRow> ReadStreakRecords(SQLiteConnection connection, LiveBotSnapshot? live)
    {
        var candidates = new List<(string Name, string Realm, string Kind, string ClassName, int Streak, string WhenUtc, string State)>();
        if (Sql.TableExists(connection, "DOLCharacters") && Sql.ColumnExists(connection, "DOLCharacters", "BestKillStreak"))
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Name, Realm, Class, BestKillStreak, BestKillStreakUtc FROM DOLCharacters WHERE BestKillStreak >= @streak";
            command.Parameters.AddWithValue("@streak", BountyHunt.StreakThatMakesWanted);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                string name = reader.GetString(0);
                bool online = live?.Players?.Any(player => string.Equals(player.Name, name, StringComparison.OrdinalIgnoreCase)) == true;
                candidates.Add((name, Text.RealmName(reader.GetInt32(1)), "Player", Text.ClassInfo(reader.GetInt32(2)).Name, reader.GetInt32(3),
                    reader.GetString(4), online ? "Online" : "Offline"));
            }
        }

        if (Sql.TableExists(connection, "offline_world_bots") && Sql.ColumnExists(connection, "offline_world_bots", "BestKillStreak"))
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Name, Realm, ClassId, BestKillStreak, BestKillStreakUtc, IsOnline, IsRetired FROM offline_world_bots WHERE BestKillStreak >= @streak";
            command.Parameters.AddWithValue("@streak", BountyHunt.StreakThatMakesWanted);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                candidates.Add((reader.GetString(0), Text.RealmName(reader.GetInt32(1)), "Bot", Text.ClassInfo(reader.GetInt32(2)).Name, reader.GetInt32(3),
                    reader.GetString(4), reader.GetBoolean(6) ? "Retired" : reader.GetBoolean(5) ? "Online" : "Offline"));
        }

        return RankedByRealm(
            candidates.OrderByDescending(candidate => candidate.Streak)
                .ThenBy(candidate => candidate.WhenUtc, StringComparer.Ordinal)
                .ThenBy(candidate => candidate.Name, StringComparer.OrdinalIgnoreCase),
            candidate => candidate.Realm, WantedListSize,
            (candidate, position, realmPosition) => new StreakRecordRow(position, candidate.Name, candidate.Realm, candidate.Kind, candidate.ClassName,
                candidate.Streak, LocalTime(candidate.WhenUtc), candidate.State, realmPosition));
    }

    private static string LocalTime(string utc) =>
        DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime parsed)
            ? parsed.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : "—";

    private LiveBotSnapshot? RequestLiveBotSnapshot()
    {
        string requestId = Guid.NewGuid().ToString("N");
        string requestPath = Path.Combine(_install.ServerDirectory, "bot-world.request");
        string temporaryPath = requestPath + $".{Environment.ProcessId}.tmp";
        try
        {
            File.WriteAllText(temporaryPath, requestId);
            File.Move(temporaryPath, requestPath, true);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
            catch (IOException)
            {
                // One fixed PID-scoped temporary name is overwritten on the next refresh, so an
                // interrupted cleanup cannot accumulate.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        DateTime deadline = DateTime.UtcNow.AddMilliseconds(LiveBotSnapshotWaitMilliseconds);
        do
        {
            LiveBotSnapshot? snapshot = TryReadLiveBotSnapshot();
            if (snapshot?.RequestId == requestId && IsLiveBotSnapshotFresh(snapshot, DateTime.UtcNow))
                return snapshot;
            Thread.Sleep(50);
        }
        while (DateTime.UtcNow < deadline);
        return null;
    }

    private LiveBotSnapshot? TryReadLiveBotSnapshot()
    {
        string path = Path.Combine(_install.ServerDirectory, "bot-world.json");
        if (!File.Exists(path))
            return null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<LiveBotSnapshot>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (IOException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsLiveBotSnapshotFresh(LiveBotSnapshot? snapshot, DateTime nowUtc)
    {
        if (snapshot?.Running != true || snapshot.Bots == null)
            return false;
        TimeSpan age = nowUtc - snapshot.UpdatedUtc.ToUniversalTime();
        return age >= TimeSpan.FromSeconds(-5) && age <= TimeSpan.FromMilliseconds(LiveBotSnapshotMaxAgeMilliseconds);
    }

    private static GroupMetadata? ParseGroupMetadata(string raw)
    {
        const string prefix = "offline-group-v1:";
        if (string.IsNullOrWhiteSpace(raw) || !raw.StartsWith(prefix, StringComparison.Ordinal))
            return null;
        try
        {
            GroupMetadata? metadata = JsonSerializer.Deserialize<GroupMetadata>(raw[prefix.Length..]);
            return string.IsNullOrWhiteSpace(metadata?.GroupId) ? null : metadata;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /* ---------------- realms at war ---------------- */

    public RvrWorldSnapshot? ReadRvrWorld()
    {
        try
        {
            string path = Path.Combine(_install.ServerDirectory, "rvr-world.json");
            if (!File.Exists(path) || new FileInfo(path).Length > 4_000_000) return null;
            // Open so that the server can replace the file while it is read (a plain ReadAllText does not allow it).
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var snapshot = JsonSerializer.Deserialize<RvrWorldSnapshot>(stream);
            _keepRelicResetUtc ??= KeepRelicReset.ReadResetUtc(_install.Database);
            return snapshot?.UpdatedUtc.ToUniversalTime() < _keepRelicResetUtc.Value ? null : snapshot;
        }
        catch (System.Data.SQLite.SQLiteException) { return null; }
        catch (IOException) { return null; }
        catch (JsonException) { return null; }
    }

    /* ---------------- realm exchange ---------------- */

    public List<AuctionRow> ReadRealmExchange()
    {
        var auctions = new List<AuctionRow>();
        if (!File.Exists(_install.Database))
            return auctions;

        using var connection = Sql.OpenReadOnly(_install.Database);
        if (!Sql.TableExists(connection, "Inventory") || !Sql.TableExists(connection, "ItemTemplate") ||
            !Sql.TableExists(connection, "ItemUnique"))
            return auctions;

        using var command = connection.CreateCommand();
        string listedUtcColumn = Sql.ColumnExists(connection, "Inventory", "RealmExchangeListedUtc")
            ? "COALESCE(i.RealmExchangeListedUtc, '')" : "''";
        command.CommandText = $"""
            SELECT COALESCE(NULLIF(u.Name, ''), NULLIF(t.Name, ''), 'Unknown item') AS ItemName,
                   COALESCE(c.Name, b.Name, 'Unknown seller') AS Seller,
                   COALESCE(u.Level, t.Level, 0) AS ItemLevel,
                   i.Count,
                   i.SellPrice,
                   CASE i.OwnerLot WHEN 65001 THEN 'Albion' WHEN 65002 THEN 'Midgard' WHEN 65003 THEN 'Hibernia' ELSE 'Unknown' END AS RealmName,
                   i.OwnerID, {listedUtcColumn} AS ListedUtc
            FROM Inventory i
            LEFT JOIN ItemTemplate t ON t.Id_nb = i.ITemplate_Id
            LEFT JOIN ItemUnique u ON u.Id_nb = i.UTemplate_Id
            LEFT JOIN DOLCharacters c ON c.DOLCharacters_ID = i.OwnerID
            LEFT JOIN offline_world_bots b ON i.OwnerID = ('offlinebot:' || b.BotId)
            WHERE i.OwnerLot IN (65001, 65002, 65003)
              AND i.SellPrice > 0
            ORDER BY RealmName, ItemLevel DESC, ItemName
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            long buyoutCopper = reader.GetInt64(4);
            string expiry = "Never (player listing)";
            if (reader.GetString(6).StartsWith("offlinebot:", StringComparison.OrdinalIgnoreCase))
            {
                expiry = "24h from first load";
                if (DateTime.TryParse(reader.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime listedUtc))
                {
                    DateTime expiresUtc = listedUtc.ToUniversalTime().AddHours(24);
                    TimeSpan remaining = expiresUtc - DateTime.UtcNow;
                    expiry = remaining <= TimeSpan.Zero ? "Expired - removing" :
                        $"{(int)remaining.TotalHours}h {remaining.Minutes:00}m • {expiresUtc.ToLocalTime():MMM d HH:mm}";
                }
            }

            auctions.Add(new AuctionRow(reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetInt32(3),
                "Fixed price", Text.FormatCopper(buyoutCopper), buyoutCopper, expiry, reader.GetString(5)));
        }

        return auctions;
    }

    public List<SaleRow> ReadSales()
    {
        if (!File.Exists(_install.Database)) return [];
        using var connection = Sql.OpenReadOnly(_install.Database);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='realm_exchange_sales'";
        if (Convert.ToInt32(command.ExecuteScalar()) == 0) return [];
        command.CommandText = """
            SELECT SoldUtc, Realm, ItemName, Quantity, SellerId, SellerName, BuyerId, BuyerName, PriceCopper
            FROM realm_exchange_sales WHERE SaleSequence > 0
            ORDER BY SaleSequence DESC LIMIT 50
            """;
        using var reader = command.ExecuteReader();
        List<SaleRow> rows = [];
        while (reader.Read())
        {
            string sold = DateTime.TryParse(reader.GetString(0), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime utc)
                ? utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : reader.GetString(0);
            rows.Add(new SaleRow(sold, Text.RealmName(reader.GetInt32(1)), reader.GetString(2), reader.GetInt32(3),
                Participant(reader.GetString(4), reader.GetString(5)), Participant(reader.GetString(6), reader.GetString(7)),
                Text.FormatCopper(reader.GetInt64(8))));
        }

        return rows;
    }

    private static string Participant(string id, string name) =>
        name + (id.StartsWith("offlinebot:", StringComparison.OrdinalIgnoreCase) ? " (bot)" : " (player)");
}
