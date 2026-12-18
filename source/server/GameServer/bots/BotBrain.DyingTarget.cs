using DOL.GS;

namespace DOL.AI.Brain
{
    /// <summary>Owner 2026-12-18: a dying enemy is not abandoned (BotDyingTarget).</summary>
    public partial class BotBrain
    {
        private const long DyingTargetLogMilliseconds = 10_000;
        private long _nextDyingTargetLog;

        /// <summary>
        /// The previous enemy when it is dying and still worth finishing and the new choice is another target; otherwise null
        /// (the new choice stands). Logs TARGET_KEPT_DYING at most every <see cref="DyingTargetLogMilliseconds"/> per bot.
        /// </summary>
        private GameLiving KeepDyingTarget(GameObject previous, GameLiving picked)
        {
            if (previous is not GameLiving old || old == picked || Body == null)
                return null;
            bool live = old.IsAlive && old.ObjectState == GameObject.eObjectState.Active && old.CurrentRegion == Body.CurrentRegion;
            if (!live || old.HealthPercent >= BotDyingTarget.HealthBelowPercent)
                return null;
            bool atRange = PrefersCurrentSpellRange() || Body.ActiveWeaponSlot == eActiveWeaponSlot.Distance;
            bool inReach = Body.IsWithinRadius(old, BotDyingTarget.Reach(atRange, Body.MeleeAttackRange));
            bool fightable = AggroList.ContainsKey(old) && !AutonomousPetTargeting.IsPlayerPet(old) &&
                             !IsBreakablyControlled(old) && CanAggroTarget(old);
            if (!BotDyingTarget.Keeps(live, old.HealthPercent, inReach, fightable))
                return null;

            long now = GameLoop.GameLoopTime;
            if (now >= _nextDyingTargetLog)
            {
                _nextDyingTargetLog = now + DyingTargetLogMilliseconds;
                log.Info($"TARGET_KEPT_DYING bot=\"{Body.Name}\" id={BotBody?.DatabaseID} class=\"{BotBody?.ClassName}\" " +
                         $"target=\"{old.Name}\" health={old.HealthPercent} instead=\"{picked?.Name}\" region={Body.CurrentRegionID}");
            }
            return old;
        }
    }
}
