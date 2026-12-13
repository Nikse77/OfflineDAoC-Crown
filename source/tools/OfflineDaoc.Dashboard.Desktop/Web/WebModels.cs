#nullable enable
using System;
using System.Collections.Generic;

namespace OfflineDaoc.Dashboard.Desktop.Web;

// The shapes of the answers of the web service (see openapi.yaml). Property names go out in camelCase.

internal sealed record ProblemDto(string Code, string Message);

internal sealed record CapabilitiesDto(string Contract, string Version, string Commit, string BuildTime,
    string ServerVersion, string ServerCommit, string ServerBuildTime,
    string ClientVersion, string ClientCommit, string ClientBuildTime,
    bool ReadEnabled, bool ActionsEnabled, bool HasPicture, int MaxPageSize, bool HasClientPackage);

internal sealed record RealmCountDto(int Online, int Total);

internal sealed record AiDelayDto(double AverageMs, double PeakMs, long Samples);

internal sealed record StatusDto(DateTime? UpdatedUtc, bool Refreshing, string ServerState, double ServerMemoryMb, int OnlineBots,
    Dictionary<string, RealmCountDto> Realms, AiDelayDto? BotAiDelay);

internal sealed record GroupRefDto(string Id, string Phase, string SharedGoal, string Status, string LeaderName, string RendezvousName,
    string PullerName, string Role);

internal sealed record TaskDto(string? ObjectiveExpiresUtc, string? GroupTaskExpiresUtc, bool HasGroupClock, bool Paused,
    long RemainingMsWhenPaused, string? MeetUpDeadlineUtc);

internal sealed record ObjectiveRefDto(string Kind, string AssignmentId, string AssignedUtc, string Phase);

internal sealed record BotDto(long? Id, string Name, string Realm, string RaceName, string Gender, string ClassName, int Level,
    string ZoneName, string Activity, string State, bool CanDelete, GroupRefDto? Group, ObjectiveRefDto Objective, TaskDto Task,
    string ChatStyle);

internal sealed record BotPageDto(DateTime UpdatedUtc, int Total, int Page, int PageSize, IReadOnlyList<BotDto> Bots,
    PopulationSummaryDto? Summary = null);

internal sealed record PopulationSummaryRowDto(string Band, int SoloPve, int GroupPve, int Rvr, int Battleground,
    int Parked, int Offline, int Other, int Total, bool IsTotal);

internal sealed record PopulationSummaryDto(IReadOnlyList<PopulationSummaryRowDto> Rows);

internal sealed record GroupMemberDto(long? Id, string Name, string ClassName, int Level, string Role, bool IsOnline, string ZoneName);

internal sealed record GroupDto(string Id, string Realm, string Kind, string Phase, string SharedGoal, string Status, string LeaderName,
    string LeaderZone, string RendezvousName, string PullerName, TaskDto Task, IReadOnlyList<GroupMemberDto> Members);

internal sealed record GroupsDto(DateTime UpdatedUtc, IReadOnlyList<GroupDto> Groups);

internal sealed record ObjectiveDto(string Id, string Kind, string Name, string Owner, string State, string Phase, string Location,
    string Carrier, string Forces, long CooldownMs, long PhaseRemainingMs, bool IsCatalogOnly, bool IsActiveEvent, string Attacker);

internal sealed record ParticipantDto(string EventId, string GroupId, string Name, string Realm, string Location, string Activity,
    int X, int Y, int Z);


internal sealed record RealmCountsDto(int Albion, int Midgard, int Hibernia);

internal sealed record BattlegroundDto(string Name, int MinLevel, int MaxLevel, string CentralKeep, string Owner, RealmCountsDto Inside,
    RealmCountsDto Travelling, int Monsters);

internal sealed record KeepDto(string Name, string Location, string Realm, string OriginalRealm, int Level, string ClaimedBy);

internal sealed record LeaderDto(int Position, string Name, string Realm, string Kind, string ClassName, int Level, string RealmRank,
    long RealmPoints, int RealmPosition);

/// <summary>One occupied realm crown: the High King (player) or the King (autonomous bot).</summary>
internal sealed record RulerDto(string Realm, string Role, string Name, string Kind, string ClassName, int Level,
    string ZoneName, long RealmPoints, string AppointedUtc);

/// <summary>One line of the WANTED tab: a level 50 on a streak of deathblows and what it is worth in bounty points.</summary>
internal sealed record WantedDto(int Position, string Name, string Realm, string Kind, string ClassName, int Streak, long BountyPoints,
    string State, string Zone, int RealmPosition);

/// <summary>One line of the historical ranking: the longest streak a player or bot ever reached and when it first did (local time).</summary>
internal sealed record StreakRecordDto(int Position, string Name, string Realm, string Kind, string ClassName, int Streak, string When,
    string State, int RealmPosition);

internal sealed record RecordDto(string Id, string EventId, string Name, string Kind, string Realm, string? StartedUtc, string? EndedUtc,
    string Phase, string Outcome, string Details, int Assigned, int Present);

internal sealed record RecordPageDto(int Total, int Page, int PageSize, IReadOnlyList<RecordDto> Records);

internal sealed record PopulationSettingsDto(bool Enabled, int TargetPerRealm, int Cap36To49, int Cap50,
    int TotalCap, int CreationMinutes, int CreationBatch, int CapMinutes);

internal sealed record OptionsDto(double PlayerXpRate, double BotXpRate, bool MakeMeGm, bool RvrAnnouncements, bool PveAnnouncements,
    int LoginMinimumLevel, int LoginMaximumLevel, int StartupRampMinutes, bool PopulationEnabled, bool AutoFace,
    double ManaRegenModifier, double EnduranceRegenModifier, bool FairplayMode = false,
    bool SendAlliedBots = true, bool SendEnemyBots = false, int? ClientVisibilityDistance = null,
    bool? DisableWinterEvent = null, double? BotRr3RpRate = null, int? RelicRaidAttackers = null, int? RelicRaidDefenders = null,
    int? RelicRaidThirdRealm = null, int? RelicRaidMusterMissingGroups = null, int? DragonRaidAttackers = null,
    int? RaidMarchLeaderSpeedSongReduction = null, int? DragonAttackDamageCap = null);

internal sealed record GoalWeightsDto(int SoloPve, int GroupPve, int Rvr, int Battlegrounds);

internal sealed record GoalsDto(GoalWeightsDto Levels1To14, GoalWeightsDto Levels15To19, GoalWeightsDto Levels20To24,
    GoalWeightsDto Levels25To29, GoalWeightsDto Levels30To35, GoalWeightsDto Levels36To49, GoalWeightsDto Level50);

// The requests of the actions (phase 2) and the answer for a queued one.

internal sealed record StartServerRequest(bool? IgnoreLowMemory);

internal sealed record StopServerRequest(string? Confirm, bool? ForceIfNotStartedHere, string? ConfirmForce);

internal sealed record CreateBotsRequest(string? Realm, int Count, int Level, int? ClassId = null);

internal sealed record DeleteMatchingBotsRequest(int? Level, int? ClassId, string? Confirm);

internal sealed record BotClassDto(int Realm, string RealmName, int ClassId, string ClassName);

internal sealed record ConfirmRequest(string? Confirm);

internal sealed record EventRequest(int? ActingRealm, string? Confirm);

internal sealed record JobDto(string Id, string Kind, string State, DateTime CreatedUtc, DateTime? FinishedUtc, int Done, int Total, string? Message);

internal sealed record MapZoneDto(int ZoneId, string Name, int Column, int Row, int Width, int Height, string Image);

internal sealed record MapPointDto(string Kind, string Name, string Realm, string ClassName, int Level, bool IsAlive, double Column, double Row);

internal sealed record MapDto(string Id, string Kind, string Realm, string Title, int Columns, int Rows, IReadOnlyList<MapZoneDto> Zones,
    IReadOnlyList<MapPointDto> Points);

internal sealed record MapsDto(DateTime UpdatedUtc, int BlocksToPixels, IReadOnlyList<MapDto> Maps, int Elsewhere);

// The CLASS SKILLS tab: the classes of each realm, and the spells of a class (ClassSkills).
internal sealed record ClassRefDto(int Id, string Name);

internal sealed record RealmClassesDto(string Realm, IReadOnlyList<ClassRefDto> Classes);

internal sealed record SkillLevelDto(int Level, string Description);

internal sealed record SkillEffectDto(string Effect, IReadOnlyList<SkillLevelDto> Levels);

internal sealed record SkillLineDto(string Name, bool BaseLine, bool Styles, IReadOnlyList<SkillEffectDto> Effects);

internal sealed record SkillSpecDto(string Name, IReadOnlyList<SkillLineDto> Lines);

internal sealed record ClassBuildDto(string Build, int Bots);

internal sealed record ClassSkillsDto(int Id, string Name, string Realm, IReadOnlyList<ClassBuildDto> Builds,
    IReadOnlyList<SkillSpecDto> Specs);
