using System;

namespace DOL.GS;

public static class RealmRaidRecruitmentPolicy
{
    public const int MaximumBots = 300;
    public const int MaximumParties = (MaximumBots + 7) / 8;
    public const int AutonomousMinimumPresent = 200;
    public const int MinimumParties = AutonomousMinimumPresent / 8;
    public const long AutonomousMinimumStagingMilliseconds = 15 * 60_000L;
    public const long AutonomousStagingLimitMilliseconds = 90 * 60_000L;
    public const long BattleMilliseconds = 4 * 60 * 60_000L;
    public const double NewEventChance = .20;
    public const double JoinExistingChance = .95;

    // An automatic rally that has waited most of its window with a nearly full
    // roster goes in rather than failing outright. Caer Sidi failed twice in one
    // run with 196 and 186 of the 200 required bots at its entrance.
    public const long AutonomousLateStartMilliseconds = 75 * 60_000L;
    public const int AutonomousLateStartMinimumPresent = 180;

    public static bool Eligible(int level, bool autonomous, bool temporary, bool playerLed) =>
        level == 50 && autonomous && !temporary && !playerLed;

    public static bool CanOpenEvent(bool forced, bool sameRealmEvent, bool sameEncounterEvent) =>
        !sameEncounterEvent && (forced || !sameRealmEvent);

    // Forced raids (started by the player) go in as soon as 200 are staged and, for a dragon,
    // it has landed. They have no staging or battle time limit: they run until the encounter
    // is defeated, the player presses Stop event, or the server stops.
    public static bool Ready(bool forced, long elapsed, int present, bool landed) =>
        elapsed >= (forced ? 0 : AutonomousMinimumStagingMilliseconds) &&
        (present >= AutonomousMinimumPresent ||
         !forced && elapsed >= AutonomousLateStartMilliseconds && present >= AutonomousLateStartMinimumPresent) &&
        landed;

    // 2026-10-16 (owner's session): the automatic Tuscaran rally needed 84 minutes to gather 200 at Hagall, so the one
    // 90-minute staging clock left 6 minutes for the trip to the dungeon and it failed with 93 there. A slow hub leaves
    // after HubPatienceMilliseconds with HubEarlyDepartureMinimum present (late arrivals join the expedition directly),
    // and after leaving the raid always gets PostDepartureStagingMilliseconds to stage.
    public const long HubPatienceMilliseconds = 30 * 60_000L;
    public const int HubEarlyDepartureMinimum = 120;
    public const long PostDepartureStagingMilliseconds = 45 * 60_000L;

    public static bool DepartHub(bool alreadyDeparted, int presentBots, long elapsed = 0) =>
        alreadyDeparted || presentBots >= AutonomousMinimumPresent ||
        elapsed >= HubPatienceMilliseconds && presentBots >= HubEarlyDepartureMinimum;

    public static bool StagingExpired(bool forced, long elapsed, int present = 0, bool landed = true) =>
        !forced && elapsed >= AutonomousStagingLimitMilliseconds &&
        !(present >= AutonomousMinimumPresent && !landed);

    /// <summary>When an automatic rally's staging ends: 90 minutes after it opened, but never sooner than 45 minutes
    /// after its parties left the hub (departedTick 0 = not yet).</summary>
    public static long StagingDeadline(long created, long departedTick) =>
        Math.Max(created + AutonomousStagingLimitMilliseconds,
            departedTick > 0 ? departedTick + PostDepartureStagingMilliseconds : 0);

    public static bool StagingExpired(bool forced, long now, long created, long departedTick, int present, bool landed) =>
        !forced && now >= StagingDeadline(created, departedTick) &&
        !(present >= AutonomousMinimumPresent && !landed);

    // Owner 2026-10-29: rallies failed with bots still arriving (Albion dragon: 170 there, 84 on the way). A bot that
    // arrives with less than 10 minutes left gives the rally 10 more minutes, up to 30 minutes past its deadline.
    public const long ArrivalExtensionMilliseconds = 10 * 60_000L;
    public const long MaximumExtensionMilliseconds = 30 * 60_000L;

    /// <summary>The staging deadline after arrivals: lastArrival + 10 min when that is later, never past deadline + 30 min.</summary>
    public static long ExtendedStagingDeadline(long deadline, long lastArrivalTick) =>
        lastArrivalTick <= 0 ? deadline :
        Math.Min(deadline + MaximumExtensionMilliseconds, Math.Max(deadline, lastArrivalTick + ArrivalExtensionMilliseconds));

    public static bool StagingExpired(bool forced, long now, long created, long departedTick, int present, bool landed,
        long lastArrivalTick) =>
        !forced && now >= ExtendedStagingDeadline(StagingDeadline(created, departedTick), lastArrivalTick) &&
        !(present >= AutonomousMinimumPresent && !landed);

    public static bool BattleExpired(bool forced, long now, long deadline) => !forced && now >= deadline;

    /// <summary>A raid party that lost members (but still exists) takes replacements up to its size when it joined.</summary>
    public static bool NeedsReplacement(int target, int members) => members > 0 && members < target;

    /// <summary>Owner 2026-11-25: replacements are taken only before the raid leaves the hub or starts.</summary>
    public static bool MayReplace(bool hubDeparted, bool started) => !hubDeparted && !started;

    /// <summary>Owner 2026-11-25: one real ticket leg serves a party of two to eight autonomous bots.</summary>
    public static bool CanShareTicket(int members, int roster) => members >= 2 && members <= 8 && roster == members;
}
