using System.ComponentModel;
using DOL.GS;
using OfflineDaoc.Launcher;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// One character of the roster, as the launcher shows it. The task clocks are display-only: they are
/// recomputed from the published deadlines every second and never contact the server.
/// </summary>
internal sealed class BotRow : INotifyPropertyChanged
{
    public BotRow(long? botId, string name, string realm, string raceName, string gender, string className, int level,
        string zoneName, string activity, bool isOnline, bool canDelete, bool deletionQueued,
        string groupId, string groupPhase, string groupGoal, string groupStatus,
        string objectiveKind, string objectiveAssignmentId, string objectiveAssignedUtc, string objectivePhase,
        string chatStyle)
    {
        BotId = botId;
        Name = name;
        Realm = realm;
        RaceName = raceName;
        Gender = gender;
        ClassName = className;
        Level = level;
        ZoneName = zoneName;
        Activity = activity;
        IsOnline = isOnline;
        CanDelete = canDelete;
        DeletionQueued = deletionQueued;
        GroupId = groupId;
        GroupPhase = groupPhase;
        GroupGoal = groupGoal;
        GroupStatus = groupStatus;
        ObjectiveKind = objectiveKind;
        ObjectiveAssignmentId = objectiveAssignmentId;
        ObjectiveAssignedUtc = objectiveAssignedUtc;
        ObjectivePhase = objectivePhase;
        ChatStyle = chatStyle;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public long? BotId { get; }
    public string Name { get; }
    public string Realm { get; }
    public string RaceName { get; }
    public string Gender { get; }
    public string ClassName { get; }
    public int Level { get; }
    public string ZoneName { get; }
    public string Activity { get; }
    public bool IsOnline { get; }
    public bool CanDelete { get; }
    public bool DeletionQueued { get; }
    public string GroupId { get; }
    public string GroupPhase { get; }
    public string GroupGoal { get; }
    public string GroupStatus { get; }
    public string ObjectiveKind { get; }
    public string ObjectiveAssignmentId { get; }
    public string ObjectiveAssignedUtc { get; }
    public string ObjectivePhase { get; }
    public string ChatStyle { get; }

    public string ObjectiveExpiresUtc { get; init; } = string.Empty;
    public bool HasGroupTaskClock { get; init; }
    public bool TaskTimerPaused { get; init; }
    public long TaskRemainingMilliseconds { get; init; }
    public string GroupTaskExpiresUtc { get; init; } = string.Empty;
    public string MeetUpDeadlineUtc { get; init; } = string.Empty;
    public string GroupLeaderName { get; init; } = string.Empty;
    public string GroupRendezvousName { get; init; } = string.Empty;
    public string GroupPullerName { get; init; } = string.Empty;
    public string GroupRole { get; init; } = string.Empty;
    public string ParkingDesired { get; init; } = "active";
    public string ParkingEffective { get; init; } = "active";
    public bool ParkingPausable { get; init; }
    public bool ParkingInGroup { get; init; }
    public string ParkingDesiredUtc { get; init; } = string.Empty;
    public string ParkingEffectiveUtc { get; init; } = string.Empty;
    public string ParkingResumedUtc { get; init; } = string.Empty;
    public string ParkingReason { get; init; } = string.Empty;
    public bool IsParked => PopulationPlan.IsParked(ParkingDesired);

    public long? AssemblyRemainingMilliseconds => IsOnline &&
        GroupPhase is "Leader staging" or "Meeting up"
            ? TaskTimerDisplay.Remaining(MeetUpDeadlineUtc, DateTime.UtcNow) : null;

    public long? RemainingMilliseconds => !IsOnline || DeletionQueued || GroupPhase == "Player-led" ? null :
        AssemblyRemainingMilliseconds ?? (HasGroupTaskClock && TaskTimerPaused
            ? TaskRemainingMilliseconds
            : TaskTimerDisplay.Remaining(HasGroupTaskClock ? GroupTaskExpiresUtc : ObjectiveExpiresUtc, DateTime.UtcNow));

    public string TaskRemaining => string.Equals(ParkingDesired, "parked", StringComparison.OrdinalIgnoreCase) ? "Parked" :
        !IsOnline ? "Offline" : GroupPhase == "Player-led" ? "Player-led" :
        GroupPhase == "Leader staging" && AssemblyRemainingMilliseconds is long staging
            ? TaskTimerDisplay.Format(staging) + " (staging)" :
        GroupPhase == "Meeting up" && AssemblyRemainingMilliseconds is long meetup
            ? TaskTimerDisplay.Format(meetup) + " (meetup)" :
        ObjectiveAssignmentId.StartsWith("between-pve-services-", StringComparison.Ordinal)
            ? "Town " + TaskTimerDisplay.Format(RemainingMilliseconds ?? 0) :
        RemainingMilliseconds is long remaining
            ? TaskTimerDisplay.Format(remaining) + (HasGroupTaskClock && TaskTimerPaused ? " (paused)" : string.Empty) : "—";

    /// <summary>What the "task left" column sorts by: bots without a deadline go last.</summary>
    public long TaskSortKey => RemainingMilliseconds ?? long.MaxValue;

    public string GroupTimerText => GroupPhase switch
    {
        "Leader staging" => "LEADER STAGING: " + TaskTimerDisplay.Format(AssemblyRemainingMilliseconds ?? 0),
        "Meeting up" => "MEETUP LEFT: " + TaskTimerDisplay.Format(AssemblyRemainingMilliseconds ?? 0),
        _ => "TASK LEFT: " + TaskRemaining,
    };

    public string NameWithMeetUpTimer => IsOnline && GroupPhase == "Meeting up" &&
        TaskTimerDisplay.Remaining(MeetUpDeadlineUtc, DateTime.UtcNow) is long remaining
            ? $"{Name} ({TaskTimerDisplay.Format(remaining)})" : Name;

    public string State => DeletionQueued ? "Deleting…" :
        string.Equals(ParkingDesired, "parked", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(ParkingEffective, "parked", StringComparison.OrdinalIgnoreCase) ? "Parked" :
        string.Equals(ParkingDesired, "parked", StringComparison.OrdinalIgnoreCase) ? "Parking…" :
        string.Equals(ParkingDesired, "active", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(ParkingEffective, "pending", StringComparison.OrdinalIgnoreCase) ? "Resuming…" :
        IsOnline ? "Online" : "Offline";
    public string RvrFormation => GroupId.Length > 0 ? $"Warband {GroupId}" : "Solo roamer";

    /// <summary>Tells the grids that the clocks moved. Cells that are not on screen have no listener.</summary>
    public void TickClocks()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TaskRemaining)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NameWithMeetUpTimer)));
    }
}

internal sealed record GroupRow(string GroupId, string Realm, string Phase, string SharedGoal, string Status,
    string LeaderName, string RendezvousName, string PullerName, List<BotRow> Members)
{
    /// <summary>The zone the leader is in, or a dash while the server is re-electing it or it is not in the snapshot.</summary>
    public string LeaderZone => Members
        .FirstOrDefault(member => member.Name.Equals(LeaderName, StringComparison.OrdinalIgnoreCase))?.ZoneName ?? "—";
}

/// <summary>The group description a bot publishes in its itinerary (<c>offline-group-v1:</c> + JSON).</summary>
internal sealed class GroupMetadata
{
    public string GroupId { get; set; } = string.Empty;
    public string Phase { get; set; } = string.Empty;
    public string SharedGoal { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public bool HasTaskClock { get; set; }
    public bool TaskTimerPaused { get; set; }
    public long TaskRemainingMilliseconds { get; set; }
    public string TaskExpiresUtc { get; set; } = string.Empty;
    public string MeetUpDeadlineUtc { get; set; } = string.Empty;
    public string LeaderName { get; set; } = string.Empty;
    public string RendezvousName { get; set; } = string.Empty;
    public string PullerName { get; set; } = string.Empty;
    public string MemberRole { get; set; } = string.Empty;
}

internal sealed record ParkingStateRow(string Desired, string Effective, bool Pausable, bool InGroup,
    string DesiredUtc, string EffectiveUtc, string ResumedUtc, string Reason);

internal sealed record LiveBotStatus(long BotId, int Level, string ZoneName, string Activity,
    string CurrentGoal, string TargetName, string TravelDestination, string ObjectiveProgress,
    bool IsAlive, string ItineraryJson, string ObjectiveKind, string ObjectiveAssignmentId,
    string ObjectiveAssignedUtc, string ObjectivePhase, string ObjectiveExpiresUtc,
    int RegionId = 0, int X = 0, int Y = 0);

internal sealed record LivePlayerStatus(string Name, int Realm, int Level, string ClassName, bool IsAlive, int RegionId, int X, int Y);

internal sealed record LiveRulerStatus(string Realm, string Role, string Name, string Kind, string ClassName,
    int Level, string ZoneName, long RealmPoints, DateTime AppointedUtc);

internal sealed record LiveBotSnapshot(DateTime UpdatedUtc, bool Running, string RequestId, List<LiveBotStatus> Bots,
    List<LivePlayerStatus>? Players = null, List<LiveRulerStatus>? Rulers = null);

/// <summary>A bot or a player as the last refresh saw it, for the web dashboard's realm maps (owner 2026-11-18).</summary>
internal sealed record MapPoint(string Kind, string Name, string Realm, string ClassName, int Level, bool IsAlive, int RegionId, int X, int Y);

internal sealed record RvrObjective(string Kind, string Name, string Owner, string State, string Location, string Carrier,
    string Forces, string Id = "", long CooldownMilliseconds = 0, bool IsCatalogOnly = false,
    long PhaseRemainingMilliseconds = 0, string Phase = "", string Attacker = "")
{
    // Countdown reaching zero does not end an event: arrivals, landing and
    // interior staging can still be in progress. Older keep/relic snapshots
    // provide State rather than Phase, so recognize their published states too.
    public bool IsActiveEvent => !IsCatalogOnly && !IsProtectedPortal &&
        (Phase is "Muster" or "Staging" or "Waiting" or "Battle" ||
         State.StartsWith("Raid rally", StringComparison.OrdinalIgnoreCase) ||
         State.StartsWith("Keep siege rally", StringComparison.OrdinalIgnoreCase) ||
         State.StartsWith("Relic siege rally", StringComparison.OrdinalIgnoreCase) ||
         State.StartsWith("SIEGE", StringComparison.OrdinalIgnoreCase) ||
         State.StartsWith("RAID —", StringComparison.OrdinalIgnoreCase) ||
         State.StartsWith("ESCORT", StringComparison.OrdinalIgnoreCase) ||
         State.Equals("PATROL", StringComparison.OrdinalIgnoreCase) ||
         State.StartsWith("DROPPED", StringComparison.OrdinalIgnoreCase) ||
         State.StartsWith("Under attack", StringComparison.OrdinalIgnoreCase) ||
         RelicRaidStatus.IsRelicRaid(State) || RelicRaidStatus.IsDragonRaid(State));

    public string Marker => Kind == "Dragon" ? "◆ DRAGON" : Kind == "Epic dungeon" ? "◆ DUNGEON" : Kind == "Neutral raid" ? "◆ NEUTRAL RAID"
        : Kind == "Relic" ? "◆ RELIC" : Kind == "Relic keep" ? "▣ RELIC KEEP" : Kind == "Patrol" ? "▣ PATROL" : "▣ KEEP";

    // Compatibility with the last-known JSON generated by older servers.
    // Current publishers filter by the authoritative server keep flag.
    public bool IsProtectedPortal => Kind.Equals("Portal keep", StringComparison.OrdinalIgnoreCase) ||
        Name.EndsWith("Portal Keep", StringComparison.OrdinalIgnoreCase);
}

internal sealed record EventParticipant(string EventId, string GroupId, string Name, string Realm, string Location,
    string Activity, int X, int Y, int Z);

internal sealed record BattlegroundStatus(string Name, int MinLevel, int MaxLevel, string CentralKeep, string Owner,
    int AlbionInside, int MidgardInside, int HiberniaInside, int AlbionTravelling, int MidgardTravelling,
    int HiberniaTravelling, int Monsters);

internal sealed record RvrWorldSnapshot(DateTime UpdatedUtc, bool Running, List<RvrObjective> Objectives,
    List<EventParticipant>? Participants = null, List<BattlegroundStatus>? Battlegrounds = null);

internal sealed record DashboardSnapshot(string ServerState, List<BotRow> Bots, List<GroupRow> Groups,
    int Active, double ServerMemoryMb, BotAiDelayReport? BotAiDelay, double PlayerXpRate, double BotXpRate,
    bool MakeMeGm = false, RvrWorldSnapshot? RvrWorld = null, bool RvrAnnouncements = true, bool PveAnnouncements = true,
    int LoginMinimumLevel = 1, int LoginMaximumLevel = 0, int StartupRampMinutes = 15, bool PopulationEnabled = false,
    List<KeepRow>? Keeps = null, List<LeaderRow>? Leaders = null, bool AutoFace = false,
    double ManaRegenModifier = 1, double EnduranceRegenModifier = 1, List<MapPoint>? MapPoints = null, List<WantedRow>? Wanted = null, List<StreakRecordRow>? StreakRecords = null,
    bool FairplayMode = false, bool SendAlliedBots = true, bool SendEnemyBots = false, int ClientVisibilityDistance = 6000,
    bool DisableWinterEvent = false, IReadOnlyList<RulerRow>? Rulers = null, double BotRr3RpRate = 0.25,
    int RelicRaidAttackers = 80, int RelicRaidDefenders = 32, int RelicRaidThirdRealm = 0,
    int RelicRaidMusterMissingGroups = 2, int DragonRaidAttackers = 80, int RaidMarchLeaderSpeedSongReduction = 15,
    int DragonAttackDamageCap = 900);

/// <summary>One keep of the FRONTIERS tab, as the server last saved it (owner realm and the guild that claimed it).</summary>
internal sealed record KeepRow(string Name, string Location, string Realm, string OriginalRealm, int Level, string ClaimedBy);

/// <summary>One relic of the FRONTIERS tab: where it is and who carries it, as the server last saved it.</summary>
internal sealed record RelicRow(string Name, string Realm, string State, string Location, string Carrier, string Origin);

/// <summary>One line of the realm points ranking: a player character or a gamebot.</summary>
/// <remarks>
/// Position is the rank in the list of all realms (0 when the row is only in the top of its own realm); RealmPosition is the rank among
/// the rows of its realm (0 when it is only in the overall top). Owner 2026-11-20: the WANTED tab filters by realm, and each realm has its own top.
/// </remarks>
internal sealed record LeaderRow(int Position, string Name, string Realm, string Kind, string ClassName, int Level,
    string RealmRank, long RealmPoints, int RealmPosition = 0);

/// <summary>
/// One line of the WANTED tab (owner 2026-11-19): a level 50 player or gamebot on a streak of at least 2 deathblows since its last
/// death, worth <see cref="Value"/> bounty points to whoever kills it.
/// </summary>
internal sealed record WantedRow(int Position, string Name, string Realm, string Kind, string ClassName, int Streak, long Value,
    string State, string Zone, int RealmPosition = 0);

/// <summary>One occupied realm crown, or the source row the WANTED tab uses to build its rulers box.</summary>
internal sealed record RulerRow(string Realm, string Role, string Name, string Kind, string ClassName, int Level,
    string ZoneName, long RealmPoints, DateTime AppointedUtc);

/// <summary>The three fixed rows of the WANTED tab's REALM RULERS box; missing offices read "Vacant".</summary>
internal sealed record RulerLine(string Realm, string HighKing, string King);

/// <summary>
/// One line of the historical ranking (owner 2026-11-19): the longest streak of deathblows a player or gamebot ever reached and
/// when it first did.
/// </summary>
internal sealed record StreakRecordRow(int Position, string Name, string Realm, string Kind, string ClassName, int Streak,
    string When, string State, int RealmPosition = 0);

/// <summary>The "BATTLEGROUNDS" tab rows, exactly as the launcher builds them.</summary>
internal sealed record BattlegroundRow(string Battleground, string Levels, string CentralKeep, string HeldBy,
    int Albion, int Midgard, int Hibernia, int Total, string OnTheirWay);

/// <summary>The "REALM RECORDS" tab rows.</summary>
internal sealed record EventRecordRow(RealmEventRecord Record)
{
    private static string Local(string value) =>
        DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var time) ? time.ToLocalTime().ToString("g") : "Unknown / not ended";

    public string Started => Local(Record.StartedUtc);
    public string Ended => Local(Record.EndedUtc);
    public string Name => Record.Name;
    public string Kind => Record.Kind == "Relic" ? "Relic Hunt" : Record.Kind;
    public string Realm => Record.Realm;
    public string Outcome => Record.Outcome;
}
