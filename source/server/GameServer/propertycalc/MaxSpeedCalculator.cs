using System;
using System.Linq;
using DOL.AI.Brain;
using DOL.GS.Effects;
using DOL.GS.RealmAbilities;

namespace DOL.GS.PropertyCalc
{
    /// <summary>
    /// The Max Speed calculator
    /// BuffBonusCategory1 unused
    /// BuffBonusCategory2 unused
    /// BuffBonusCategory3 unused
    /// BuffBonusCategory4 unused
    /// BuffBonusMultCategory1 used for all multiplicative speed bonuses
    /// </summary>
    [PropertyCalculator(eProperty.MaxSpeed)]
    public class MaxSpeedCalculator : PropertyCalculator
    {
        public const double SPEED1 = 1.44;
        public const double SPEED2 = 1.59;
        public const double SPEED3 = 1.74;
        public const double SPEED4 = 1.89;
        public const double SPEED5 = 2.04;
        private const double SPRINT = 1.3;

        public override int CalcValue(GameLiving living, eProperty property)
        {
            if (living.IsCrowdControlled && living.effectListComponent.GetEffects().FirstOrDefault(x => x.GetType() == typeof(SpeedOfSoundECSEffect)) == null)
                return 0;

            double speedIncrease = living.BuffBonusMultCategory1.Get((int)property);
            double maxSpeedBase = living.MaxSpeedBase;

            if (living is GamePlayer player)
            {
                // Since Dark Age of Camelot's launch, we have heard continuous feedback from our community about the movement speed in our game. The concerns over how slow
                // our movement is has continued to grow as we have added more and more areas in which to travel. Because we believe these concerns are valid, we have decided
                // to make a long requested change to the game, enhancing the movement speed of all players who are out of combat. This new run state allows the player to move
                // faster than normal run speed, provided that the player is not in any form of combat. Along with this change, we have slightly increased the speed of all
                // secondary speed buffs (see below for details). Both of these changes are noticeable but will not impinge upon the supremacy of the primary speed buffs available
                // to the Bard, Skald and Minstrel.
                // - The new run speed does not work if the player is in any form of combat. All combat timers must also be expired.
                // - The new run speed will not stack with any other run speed spell or ability, except for Sprint.
                // - Pets that are not in combat have also received the new run speed, only when they are following, to allow them to keep up with their owners.

                double horseSpeed = player.IsOnHorse ? player.ActiveHorse.Speed * 0.01 : 1.0;

                if (speedIncrease > horseSpeed)
                    horseSpeed = 1.0;

                if (ServerProperties.Properties.ENABLE_PVE_SPEED)
                {
                    // OF zones technically aren't in a RvR region.
                    if (speedIncrease == 1 && !player.InCombat && !player.IsStealthed && !player.CurrentRegion.IsRvR && !player.CurrentZone.IsRvR)
                        speedIncrease *= 1.25; // New run speed is 125% when no buff.
                }

                if (player.IsEncumbered && player.Client.Account.PrivLevel == 1 && ServerProperties.Properties.ENABLE_ENCUMBERANCE_SPEED_LOSS)
                {
                    speedIncrease *= player.MaxSpeedModifierFromEncumbrance;

                    if (speedIncrease <= 0)
                        speedIncrease = 0;
                }

                // Owner 2026-12-08: carrying a relic no longer caps the speed (no speed buffs, no horse); the carrier moves like
                // everyone else. The relic raid's carrier walked at 195 while its army ran at 488.

                if (player.IsSprinting)
                    speedIncrease *= SPRINT;

                speedIncrease *= horseSpeed;
            }
            else if (living is GameNPC npc)
            {
                bool followsOwnerAtSprint = false;
                // Special handling for pets.
                if (npc.Brain is IControlledBrain brain)
                {
                    GameLiving owner = brain.Owner;

                    if (owner != null && owner == brain.Body.FollowTarget)
                    {
                        // Increase the pet's speed to match its owner's (using mount speed if applicable) when both are out of combat
                        if (!living.InCombat && !owner.InCombat)
                        {
                            GamePlayer playerOwner = brain.GetPlayerOwner();

                            if (playerOwner != null)
                            {
                                GameNPC steed = playerOwner.Steed;

                                if (steed != null)
                                    owner = steed;
                            }

                            // Only increase the pet's speed, never decrease it, so take the max of the two.
                            // Overwrite whatever speed bonuses the pet has at this point.
                            maxSpeedBase = Math.Max(maxSpeedBase, owner.MaxSpeedBase);
                            speedIncrease = Math.Max(1, (double) owner.MaxSpeed / owner.MaxSpeedBase);
                        }

                        // A pet following its owner moves at sprint speed (+30%),
                        // even in combat (This behavior has been confirmed on Uthgard for Necromancer and Cabalist pets),
                        // even if the catch up mechanic applies (to ensure it stays within the catch up radius).
                        speedIncrease *= SPRINT;
                        followsOwnerAtSprint = true;
                    }
                }

                // Owner 2026-12-18 ("uso di sprint nelle fughe"): a sprinting gamebot (the RvR melee escape) runs 30% faster, like
                // a sprinting player; a companion that already follows its owner at sprint speed is not sped up twice.
                if (!followsOwnerAtSprint && npc is GameBot { IsSprinting: true })
                    speedIncrease *= SPRINT;

                double healthPercent = living.Health / (double) living.MaxHealth;

                if (healthPercent < 0.33 && UsesNpcLowHealthSpeedPenalty(living))
                    speedIncrease *= 0.2 + healthPercent * (0.8 / 0.33); // 33% HP = full speed, 0% HP = 20% speed

                if (UsesPveOutOfCombatSpeed(
                        ServerProperties.Properties.ENABLE_PVE_SPEED,
                        living,
                        speedIncrease,
                        living.InCombat,
                        living.IsStealthed,
                        living.CurrentRegion?.IsRvR == true || living.CurrentZone?.IsRvR == true))
                    speedIncrease *= 1.25;
            }

            if (AppliesStealthSpeed(living))
                speedIncrease *= StealthSpeedMultiplier(living);

            return (int) Math.Round(maxSpeedBase * speedIncrease);
        }

        /// <summary>True for ordinary NPCs, not for players or player-like gamebots.</summary>
        public static bool UsesNpcLowHealthSpeedPenalty(GameLiving living) =>
            living is GameNPC && !GameLiving.IsPlayerLike(living);

        /// <summary>Owner 2026-11-30: the out-of-combat PvE run speed applies to players and player-like bots, never in RvR.</summary>
        public static bool UsesPveOutOfCombatSpeed(bool enabled, GameLiving living, double speedIncrease,
            bool inCombat, bool stealthed, bool inRvR) =>
            enabled && GameLiving.IsPlayerLike(living) && speedIncrease == 1 && !inCombat && !stealthed && !inRvR;

        /// <summary>
        /// Stealth movement applies to players and gamebots alike; a GM keeps the old exemption.
        /// </summary>
        private static bool AppliesStealthSpeed(GameLiving living)
        {
            if (!living.IsStealthed)
                return false;

            return living is not GamePlayer player || player.Client.Account.PrivLevel == 1;
        }

        /// <summary>
        /// The stealth movement penalty, including Mastery of Stealth and Shadow Run.
        /// </summary>
        private static double StealthSpeedMultiplier(GameLiving living)
        {
            // The ability row is loaded as MasteryOfStealthAbility; look it up by key so
            // the AtlasOF subclass and the base class both grant the bonus.
            RAPropertyEnhancer mos = living.GetAbility("AtlasOF_MasteryOfStealth") as RAPropertyEnhancer;
            double mosPoints = mos?.GetAmountForLevel(mos.Level) ?? 0;

            return StealthSpeedMultiplier(living.Level, living.GetModifiedSpecLevel(Specs.Stealth), mosPoints,
                living.effectListComponent.ContainsEffectForEffectType(eEffect.ShadowRun));
        }

        /// <summary>
        /// The pure stealth speed rule, exposed so the tests can pin the player and gamebot result.
        /// The base is 50% at Stealth 0 and 82% at full Stealth; Mastery of Stealth adds
        /// 6, 12 or 18 percentage points, so level 3 reaches 100% at full Stealth.
        /// </summary>
        public static double StealthSpeedMultiplier(int level, double stealthSpec, double mosPoints, bool shadowRun)
        {
            if (stealthSpec > level)
                stealthSpec = level;

            double multiplier = 0.50 + 0.32 * stealthSpec / level;
            multiplier += mosPoints / 100.0;

            if (shadowRun)
                multiplier *= 2;

            return multiplier;
        }
    }
}
