using System;
using System.Linq;
using System.Numerics;
using DOL.GS.Styles;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-15: stealth bots opening from stealth. A hidden autonomous assassin tries Perforate Artery when the target
    /// is in its front half, otherwise Backstab II (or Backstab) from behind, with the best anytime style as backup. A hidden
    /// autonomous archer opens with Critical Shot when the target satisfies the native conditions. Only enemy players and bots
    /// in RvR or battleground tasks are covered; companions and PvE enemies are left alone. The native StyleProcessor and
    /// RangeAttackComponent rules stay authoritative (position arcs, stealth requirement, target conditions, stealth chance).
    /// </summary>
    public static class BotStealthOpeners
    {
        public const int BackstabStyleId = 335;
        public const int BackstabTwoStyleId = 339;
        public const int PerforateArteryStyleId = 343;

        /// <summary>The short positioning attempt before falling back to the anytime style; the bot never circles the target.</summary>
        public const long PositionAttemptMilliseconds = 1_500;

        public static bool IsAssassinOpenerStyle(Style style) =>
            style != null && style.StealthRequirement && style.OpeningRequirementType == Style.eOpening.Positional &&
            style.ID is BackstabStyleId or BackstabTwoStyleId or PerforateArteryStyleId;

        /// <summary>The opener style id for the half the bot stands in; front half: Perforate Artery, rear half: Backstab II then I. Pure.</summary>
        public static int PreferredStyleId(bool targetInFrontHalf, bool hasPerforate, bool hasBackstabTwo, bool hasBackstab)
        {
            if (targetInFrontHalf)
                return hasPerforate ? PerforateArteryStyleId : 0;
            if (hasBackstabTwo)
                return BackstabTwoStyleId;
            return hasBackstab ? BackstabStyleId : 0;
        }

        /// <summary>The bot is in the target's front half. Pure geometry over the target position and facing vector.</summary>
        public static bool InFrontHalf(Vector2 targetPosition, Vector2 targetForward, Vector2 botPosition)
        {
            if (targetForward.LengthSquared() < 1e-6f)
                return true;
            return Vector2.Dot(botPosition - targetPosition, targetForward) >= 0;
        }

        /// <summary>The short positioning point in front of or behind the target, <paramref name="distance"/> away. Pure.</summary>
        public static Vector2 OpenerPoint(Vector2 targetPosition, Vector2 targetForward, float distance, bool front)
        {
            Vector2 forward = targetForward.LengthSquared() < 1e-6f ? Vector2.UnitX : Vector2.Normalize(targetForward);
            return targetPosition + (front ? forward : -forward) * Math.Max(0, distance);
        }

        /// <summary>The native Critical Shot target rule: not running, not swinging in combat, not mezzed. Pure.</summary>
        public static bool CriticalShotTargetAllowed(bool runningFast, bool swingingInCombat, bool mezzed) =>
            !runningFast && !swingingInCombat && !mezzed;

        public static bool CriticalShotTargetAllowed(GameLiving target) =>
            target != null && CriticalShotTargetAllowed(
                target.CurrentSpeed > 90,
                target.attackComponent?.AttackState == true && target.InCombat,
                target.effectListComponent?.ContainsEffectForEffectType(eEffect.Mez) == true ||
                EffectListService.GetEffectOnTarget(target, eEffect.Mez) != null);

        /// <summary>
        /// A Critical Shot may only start a new shot, never turn a shot already being aimed/fired into a Critical Shot
        /// (a player pressing the ability while firing is refused too). Pure.
        /// </summary>
        public static bool CriticalShotWindow(eRangedAttackType rangedAttackType, eRangedAttackState rangedAttackState) =>
            rangedAttackType == eRangedAttackType.Normal && rangedAttackState == eRangedAttackState.None;

        /// <summary>
        /// A Critical Shot already being aimed or fired keeps the archer hidden until the arrow resolves (the native nocking
        /// chance already decided whether the bot stayed hidden at the start of the shot). Pure.
        /// </summary>
        public static bool CriticalShotInProgress(eRangedAttackType rangedAttackType, eRangedAttackState rangedAttackState) =>
            rangedAttackType == eRangedAttackType.Critical && rangedAttackState != eRangedAttackState.None;

        /// <summary>The native chance to stay hidden while nocking an arrow: stealth spec / level, minus 20 for Critical Shot. Pure.</summary>
        public static int StealthStayChance(int stealthSpec, int level, bool criticalShot) =>
            stealthSpec * 100 / Math.Max(1, level) - (criticalShot ? 20 : 0);

        public static bool Applies(GameBot bot) =>
            bot is { IsAutonomousWorldBot: true, IsAlive: true, IsStealthed: true } &&
            bot.CharacterClass != null &&
            AutonomousObjectiveAssignments.KindFor(bot) is eAutonomousObjectiveKind.RvR or eAutonomousObjectiveKind.Battleground;

        public static bool IsEnemyRealmTarget(GameBot bot, GameLiving target) =>
            bot != null && target != null && target != bot && target.IsAlive &&
            target.ObjectState == GameObject.eObjectState.Active &&
            target is GamePlayer or GameBot &&
            target.Realm != eRealm.None && target.Realm != bot.Realm &&
            target.CurrentRegionID == bot.CurrentRegionID &&
            GameServer.ServerRules.IsAllowedToAttack(bot, target, true);

        public static bool MayOpen(GameBot bot, GameLiving target) =>
            Applies(bot) && IsEnemyRealmTarget(bot, target);

        public static Style OpenerStyle(GameBot bot, GameLiving target)
        {
            if (bot?.Styles == null || target == null || !MayOpen(bot, target))
                return null;
            bool front = InFrontHalf(target, bot);
            int id = PreferredStyleId(front, Find(bot, PerforateArteryStyleId) != null,
                Find(bot, BackstabTwoStyleId) != null, Find(bot, BackstabStyleId) != null);
            return id == 0 ? null : Find(bot, id);
        }

        public static bool InFrontHalf(GameLiving target, GameLiving bot) =>
            target.IsObjectInFront(bot, 180);

        private static Style Find(GameBot bot, int styleId) =>
            bot.Styles.FirstOrDefault(style => style != null && style.ID == styleId && IsAssassinOpenerStyle(style));

        public static Vector2 TargetForward(GameLiving target)
        {
            Point2D ahead = target.GetPointFromHeading(target.Heading, 1_000);
            Vector2 forward = new(ahead.X - target.X, ahead.Y - target.Y);
            return forward.LengthSquared() < 1e-6f ? Vector2.UnitX : Vector2.Normalize(forward);
        }

        public static Vector3 OpenerPosition(GameLiving target, bool front, float distance)
        {
            Vector2 point = OpenerPoint(new Vector2(target.X, target.Y), TargetForward(target), distance, front);
            return new Vector3(point.X, point.Y, target.Z);
        }

        public static bool CanAttemptCriticalShot(GameBot bot, GameLiving target, int endurance)
        {
            if (!MayOpen(bot, target) || bot.Inventory == null || bot.CharacterClass == null ||
                !BotRangedCombat.IsDedicatedArcher((eCharacterClass)bot.CharacterClass.ID))
                return false;
            if (!BotRangedCombat.CanUse(bot, bot.Inventory.GetItem(eInventorySlot.DistanceWeapon)) ||
                !bot.HasAbility(Abilities.Critical_Shot) ||
                endurance < RangeAttackComponent.CRITICAL_SHOT_ENDURANCE_COST)
                return false;
            if (bot.rangeAttackComponent == null ||
                !CriticalShotWindow(bot.rangeAttackComponent.RangedAttackType, bot.rangeAttackComponent.RangedAttackState))
                return false;
            if (bot.effectListComponent != null &&
                (bot.effectListComponent.ContainsEffectForEffectType(eEffect.SureShot) ||
                 bot.effectListComponent.ContainsEffectForEffectType(eEffect.RapidFire) ||
                 bot.effectListComponent.ContainsEffectForEffectType(eEffect.TrueShot) ||
                 bot.effectListComponent.ContainsEffectForEffectType(eEffect.Volley)))
                return false;
            return CriticalShotTargetAllowed(target);
        }
    }
}
