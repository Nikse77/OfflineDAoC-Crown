namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-06: pure rule for the generic recovery wake. A solo RvR recovery keeps its
    /// rest while the bot is still in its realm, alone, stationary and out of combat; every old
    /// exemption keeps the same meaning.
    /// </summary>
    public static class AutonomousRecoveryWakePolicy
    {
        public static bool IsSoloRvrRestEligible(bool isRvr, bool grouped, bool moving,
            bool restBlocked, bool hostileTarget) =>
            isRvr && !grouped && !moving && !restBlocked && !hostileTarget;

        public static bool ShouldWakeRecovery(bool isRecoveryResting, bool recoveringAtCurrentCamp,
            bool dungeonRouteResting, bool battlegroundPortalRest, bool battlegroundRegroupRest,
            bool regroupPhase, bool townIdle, bool soloRvrRest) =>
            isRecoveryResting && !recoveringAtCurrentCamp && !dungeonRouteResting &&
            !battlegroundPortalRest && !battlegroundRegroupRest && !regroupPhase &&
            !townIdle && !soloRvrRest;
    }
}
