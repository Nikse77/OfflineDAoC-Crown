using System.Linq;
using DOL.GS;
using DOL.GS.SkillHandler;

namespace DOL.AI.Brain
{
    /// <summary>
    /// Tanks use Protect, Guard and Intercept as players do (owner 2026-10-29: bots only ever taunted). In a group fight,
    /// once a second: Protect sits on the group's healer (or the squishy member being hit), so the monsters' anger at it
    /// goes to the tank; Guard, only with a shield in use, covers the squishiest member a monster is hitting in melee
    /// (otherwise the healer); Intercept, on its one-minute reuse, takes the blows for a squishy member below half health
    /// being hit next to the tank. The existing priority taunt still pulls monsters off group members.
    /// Owner 2026-12-17: in RvR (UsesRvrTankRules) only casters, healers and players are covered, and enemy players and bots
    /// in melee reach count as hitting them (the monster-only check never fired against players or bots).
    /// </summary>
    public partial class BotBrain
    {
        private long _nextTankPeelTick;
        public const int InterceptHealthPercent = 50;

        private void MaintainTankPeel()
        {
            GameBot bot = BotBody;
            long now = GameLoop.GameLoopTime;
            if (bot?.Group == null || bot.Group.MemberCount < 2 || !bot.IsAlive || bot.IsIncapacitated || now < _nextTankPeelTick)
                return;
            _nextTankPeelTick = now + 1_000;
            bool guard = bot.HasAbility(Abilities.Guard), protect = bot.HasAbility(Abilities.Protect),
                intercept = bot.HasAbility(Abilities.Intercept);
            if (!guard && !protect && !intercept)
                return;

            bool rvr = UsesRvrTankRules;
            GameLiving[] squishies = bot.Group.GetMembersInTheGroup()
                .Where(member => member != null && member != bot && member.IsAlive &&
                    member.CurrentRegion == bot.CurrentRegion && bot.IsWithinRadius(member, ProtectAbilityHandler.PROTECT_DISTANCE) &&
                    PeelClass(member) is eCharacterClass characterClass && BotPartyRoles.For(characterClass) != BotPartyRole.Tank &&
                    (!rvr || IsRvrProtectedMember(member)))
                .ToArray();
            if (squishies.Length == 0)
                return;
            GameLiving threatened = squishies.Where(member => rvr ? BeingHitInMeleeRvr(member) : BeingHitInMelee(member))
                .OrderBy(member => member.HealthPercent).FirstOrDefault();
            GameLiving healer = squishies.FirstOrDefault(member =>
                PeelClass(member) is eCharacterClass characterClass && BotPartyRoles.IsHealingClass(characterClass));

            if (protect && (healer ?? threatened) is GameLiving protectTarget)
                Apply(eEffect.Protect, protectTarget);
            if (guard && ShieldInUse(bot) && (threatened ?? healer) is GameLiving guardTarget &&
                Apply(eEffect.Guard, guardTarget) && rvr && guardTarget == threatened)
                LogRvrTankProtect("guard", threatened, null, $"health={threatened.HealthPercent}");
            if (intercept && threatened != null && threatened.HealthPercent < InterceptHealthPercent &&
                bot.IsWithinRadius(threatened, InterceptAbilityHandler.INTERCEPT_DISTANCE) &&
                bot.GetAbility(Abilities.Intercept) is Ability interceptAbility && bot.GetSkillDisabledDuration(interceptAbility) <= 0)
            {
                InterceptAbilityHandler.CheckExistingEffectsOnTarget(bot, threatened, false, out bool ours, out var other);
                if (!ours && other == null)
                {
                    InterceptAbilityHandler.CancelOurEffectThenAddOnTarget(bot, threatened);
                    bot.DisableSkill(interceptAbility, InterceptAbilityHandler.REUSE_TIMER);
                    if (rvr)
                        LogRvrTankProtect("intercept", threatened, null, $"health={threatened.HealthPercent}");
                }
            }
        }

        /// <summary>Puts Guard or Protect on the target; true when it was newly applied.</summary>
        private bool Apply(eEffect kind, GameLiving target)
        {
            if (kind == eEffect.Guard)
            {
                GuardAbilityHandler.CheckExistingEffectsOnTarget(Body, target, false, out bool ours, out var other);
                if (ours || other != null)
                    return false;
                GuardAbilityHandler.CancelOurEffectThenAddOnTarget(Body, target);
                return true;
            }
            else
            {
                ProtectAbilityHandler.CheckExistingEffectsOnTarget(Body, target, false, out bool ours, out var other);
                if (ours || other != null)
                    return false;
                ProtectAbilityHandler.CancelOurEffectThenAddOnTarget(Body, target);
                return true;
            }
        }

        private static eCharacterClass? PeelClass(GameLiving member) => member switch
        {
            GameBot { CharacterClass: not null } memberBot => (eCharacterClass)memberBot.CharacterClass.ID,
            GamePlayer { CharacterClass: not null } player => (eCharacterClass)player.CharacterClass.ID,
            _ => null,
        };

        /// <summary>A monster in melee range is attacking this member.</summary>
        private static bool BeingHitInMelee(GameLiving member)
        {
            foreach (GameNPC npc in member.GetNPCsInRadius(400))
                if (npc.IsAlive && npc.TargetObject == member && (npc.IsAttacking || npc.InCombat) &&
                    npc.IsWithinRadius(member, npc.MeleeAttackRange + 50) && npc is not GameBot)
                    return true;
            return false;
        }

        /// <summary>RvR: an enemy player, bot or monster in melee reach is attacking this member.</summary>
        private static bool BeingHitInMeleeRvr(GameLiving member)
        {
            bool Hits(GameLiving enemy) => enemy.IsAlive && enemy.Realm != member.Realm && enemy.TargetObject == member &&
                (enemy.IsAttacking || enemy.InCombat) && enemy.IsWithinRadius(member, enemy.MeleeAttackRange + 50);
            foreach (GamePlayer player in member.GetPlayersInRadius(400))
                if (Hits(player)) return true;
            foreach (GameNPC npc in member.GetNPCsInRadius(400))
                if (!AutonomousPetTargeting.IsPlayerPet(npc) && Hits(npc)) return true;
            return false;
        }

        private static bool ShieldInUse(GameBot bot) =>
            bot.ActiveWeaponSlot == eActiveWeaponSlot.Standard &&
            bot.Inventory?.GetItem(eInventorySlot.LeftHandWeapon) is { Object_Type: (int)eObjectType.Shield };
    }
}
