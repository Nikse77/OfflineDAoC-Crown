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
    /// <summary>
    /// A failed plan this close to the first one of the series counts as the same spot: the widest floor step (768) plus a margin,
    /// so the floor steps between two failures do not start the count again (2026-12-06 review: with 96 units a bot stepped
    /// 300 units onto a floor that led nowhere was never released).
    /// </summary>
    public const float SameSpotRadius = WideFloorRadius + 32;

    /// <summary>Consecutive failed plans from the same spot after which the bot is released.</summary>
    public const int FailuresBeforeRelease = 3;

    /// <summary>The first floor search around the bot (the old keep-travel step).</summary>
    public const float NearFloorRadius = 300;

    /// <summary>The wider floor search, the radius the stuck watchdog calls the void.</summary>
    public const float WideFloorRadius = 768;

    /// <summary>The count of consecutive failed plans after one more: it goes on only when the bot has not left the spot where
    /// the series began. A search stopped by its work limit is not a failure of the ground and leaves the count as it is.</summary>
    public static int CountFailure(Vector3? anchor, Vector3 current, int previousFailures, bool plannerLimit = false) =>
        plannerLimit
            ? previousFailures
            : anchor.HasValue && Vector3.Distance(anchor.Value, current) <= SameSpotRadius
                ? previousFailures + 1
                : 1;

    /// <summary>The spot the series is measured from: where its first counted failure happened (an uncounted one changes nothing).</summary>
    public static Vector3? Anchor(Vector3? anchor, Vector3 current, int failures, bool plannerLimit = false) =>
        plannerLimit ? anchor : failures == 1 || !anchor.HasValue ? current : anchor;

    /// <summary>True when the bot is stranded and must be released instead of retrying.</summary>
    public static bool MustRelease(int failuresAtSpot) => failuresAtSpot >= FailuresBeforeRelease;
}
