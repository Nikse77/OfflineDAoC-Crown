using System.Numerics;

namespace DOL.GS;

/// <summary>
/// Owner 2026-12-06: a bot that cannot plan any route from where it stands (a hole in the frontier navmesh, e.g. west of
/// Dun nGed: Maela, leader of hibernia-06f74b-293, retried rvr-roam-103 from the same spot for good; Deirininrin 58 times
/// in two hours on 2026-12-03) is taken away "come una morte più release": the same succession, the same release point and
/// the same waiting state as a casualty, without any consequence of a real death. Pure rules, so they can be tested.
/// </summary>
public static class AutonomousStrandedRecovery
{
    /// <summary>Two failed plans this close together count as the same spot.</summary>
    public const float SameSpotRadius = 96;

    /// <summary>Consecutive failed plans from the same spot after which the bot is released.</summary>
    public const int FailuresBeforeRelease = 3;

    /// <summary>The first floor search around the bot (the old keep-travel step).</summary>
    public const float NearFloorRadius = 300;

    /// <summary>The wider floor search, the radius the stuck watchdog calls the void.</summary>
    public const float WideFloorRadius = 768;

    /// <summary>The count of consecutive failed plans after one more: it goes on only when the bot has not moved.</summary>
    public static int CountFailure(Vector3? previousSpot, Vector3 current, int previousFailures) =>
        previousSpot.HasValue && Vector3.Distance(previousSpot.Value, current) <= SameSpotRadius
            ? previousFailures + 1
            : 1;

    /// <summary>True when the bot is stranded and must be released instead of retrying.</summary>
    public static bool MustRelease(int failuresAtSpot) => failuresAtSpot >= FailuresBeforeRelease;
}
