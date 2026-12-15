using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.GS;

namespace DOL.AI.Brain
{
    /// <summary>
    /// Owner 2026-12-15 (BossFightTactics): the brain's side of the epic boss fight module. The ordinary brain calls these at fixed points
    /// (the aggro turn, the melee start, the healer station, the heal choice and reservation); outside an epic boss fight they all leave
    /// the ordinary rules alone.
    /// </summary>
    public partial class BotBrain
    {
        private long _nextBossStepBack, _bossStepBackUntil, _nextBossStepBackLog;
        private readonly BossFightTactics.HealCounts _bossHealsCast = new();

        private bool IsMainHealerClass => BotBody?.CharacterClass != null &&
            BossFightTactics.IsMainHealer((eCharacterClass)BotBody.CharacterClass.ID);

        /// <summary>A caster or healer fighting an epic boss now.</summary>
        private bool BossFightKeeper => BossFightMode.KeepsDistance(BotBody) && BossFight() != null;

        /// <summary>A main healer fighting an epic boss: it heals the tanks first and spends the least mana.</summary>
        private bool BossFightTanksFirst => IsMainHealerClass && BossFight() != null;

        /// <summary>Called by GameBot.StartAttack: a caster or healer in an epic boss fight never swings a weapon.</summary>
        public bool RefusesMeleeInBossFight(GameObject target) =>
            target is GameLiving && BossFightMode.KeepsDistance(BotBody) &&
            BossFightTactics.RefusesMelee(BossFight() != null, true, Body.ActiveWeaponSlot == eActiveWeaponSlot.Distance);

        /// <summary>A tank, for the main healers' order: a bot or a player of a tank class.</summary>
        private static bool IsTankPatient(GameLiving living) =>
            living is GameBot bot ? BotPartyRoles.IsTank(bot)
            : living is GamePlayer { CharacterClass: { } characterClass } &&
              BotPartyRoles.For((eCharacterClass)characterClass.ID) == BotPartyRole.Tank;

        /// <summary>The ordinary order (the lower health) or, for a main healer against an epic boss, tanks first.</summary>
        private static bool PrefersPatient(GameLiving candidate, GameLiving current, bool tanksFirst) =>
            tanksFirst
                ? BossFightTactics.PrefersPatient(IsTankPatient(candidate), candidate.HealthPercent, current != null,
                    current != null && IsTankPatient(current), current?.HealthPercent ?? 0)
                : current == null || candidate.HealthPercent < current.HealthPercent;

        /// <summary>
        /// The aggro turn of a caster or healer fighting an epic boss: it stops any melee, walks to its place around the boss (also while
        /// it fights), steps back when it is too near the boss, and a main healer outside its support role only heals. True when the turn
        /// is used; false leaves it to the ordinary rules.
        /// </summary>
        private bool TryBossFightTurn()
        {
            if (BotBody == null || !BossFightMode.KeepsDistance(BotBody))
                return false;
            GameNPC boss = BossFight();
            if (boss == null)
                return false;
            long now = GameLoop.GameLoopTime;
            if (Body.attackComponent?.AttackState == true && Body.ActiveWeaponSlot != eActiveWeaponSlot.Distance)
                Body.StopAttack();
            if (Body.IsMezzed || Body.IsStunned || Body.IsCasting)
                return false;
            if (BossFightMode.PlaceToWalk(BotBody, now) is { } place)
            {
                // A healer stops on the way to heal an emergency of its group, then walks on.
                if (IsHealer && BossFightTactics.HealsOnTheWay(LowestGroupHealthPercent()))
                {
                    Body.StopMoving();
                    if (CheckHeals())
                        return true;
                }
                StopWalkingToStation();
                Body.StopFollowing();
                BotBody.WalkTo(place, BotBody.MaxSpeed);
                return true;
            }
            float distance = Vector2.Distance(new(Body.X, Body.Y), new(boss.X, boss.Y));
            if (now < _bossStepBackUntil && Body.IsMoving && distance < BossFightTactics.StepBackTo - 50)
                return true;
            if (now >= _nextBossStepBack && BossFightTactics.NeedsStepBack(distance, Body.IsCasting))
            {
                Vector2 point = BossFightTactics.StepBackPoint(new(boss.X, boss.Y), new(Body.X, Body.Y));
                Vector3 spot = OnTheFloor(new Vector3(point.X, point.Y, Body.Z));
                StopWalkingToStation();
                Body.StopFollowing();
                BotBody.WalkTo(spot, BotBody.MaxSpeed);
                _nextBossStepBack = now + BossFightTactics.StepBackIntervalMilliseconds;
                _bossStepBackUntil = now + BossFightTactics.StepBackWalkMilliseconds;
                if (now >= _nextBossStepBackLog)
                {
                    _nextBossStepBackLog = now + BossFightTactics.StepBackLogIntervalMilliseconds;
                    log.Info($"BOSS_FIGHT_STEP_BACK bot=\"{Body.Name}\" class=\"{BotBody.ClassName}\" boss=\"{boss.Name}\" distance={(int)distance} " +
                             $"to={(int)spot.X},{(int)spot.Y},{(int)spot.Z} region={Body.CurrentRegionID}");
                }
                return true;
            }
            // A main healer keeps its mana for the heals: no attack spell. In its support role (PerformGroupSupport) it never attacks.
            if (IsMainHealerClass && !HoldsExclusiveSupportRole())
            {
                CheckHeals();
                return true;
            }
            return false;
        }

        /// <summary>The health of the most hurt living member of the healer's group in its heal reach (the healer included).</summary>
        private int LowestGroupHealthPercent()
        {
            int lowest = Body.HealthPercent;
            if (Body.Group is Group group)
                foreach (GameLiving member in group.GetMembersInTheGroup())
                    if (member.IsAlive && member.HealthPercent < lowest && InSupportReach(member))
                        lowest = member.HealthPercent;
            return lowest;
        }

        /// <summary>
        /// A main healer against an epic boss spends the least mana that heals the wound: a group heal when enough of its group need it,
        /// else the smallest single heal that covers the wound (the big heal and the instant heal only when BossFightMode allows them).
        /// Cures and heals over time are kept as chosen.
        /// </summary>
        private Spell BossFightHeal(Spell chosen, GameLiving patient, int groupPatients, bool instantAllowed, bool bigAllowed, bool emergency)
        {
            if (chosen == null || patient == null ||
                chosen != BotBody.HealInstant && chosen != BotBody.HealBig && chosen != BotBody.HealEfficient &&
                chosen != BotBody.HealGroup && chosen != BotBody.HealInstantGroup)
                return chosen;
            if (BossFightTactics.GroupHealWorthIt(groupPatients) && Body.Group?.IsInTheGroup(patient) == true && CheckHealSpell(BotBody.HealGroup))
                return BotBody.HealGroup;
            var options = new List<Spell>(3);
            if (CheckHealSpell(BotBody.HealEfficient))
                options.Add(BotBody.HealEfficient);
            if (bigAllowed && CheckHealSpell(BotBody.HealBig) && !options.Contains(BotBody.HealBig))
                options.Add(BotBody.HealBig);
            if (emergency && instantAllowed && CheckHealSpell(BotBody.HealInstant) && !options.Contains(BotBody.HealInstant))
                options.Add(BotBody.HealInstant);
            if (options.Count == 0)
                return chosen;
            int best = BossFightTactics.ChooseHeal(options.Select(spell => GameBot.HealAmount(spell, patient)).ToArray(),
                options.Select(spell => BotBody.PowerCost(spell)).ToArray(), patient.MaxHealth - patient.Health);
            return best < 0 ? chosen : options[best];
        }

        /// <summary>Counts a heal cast in an epic boss fight for the BOSS_FIGHT_HEAL line.</summary>
        private void CountBossHeal(Spell spell, GameLiving patient)
        {
            if (spell == null)
                return;
            if (spell == BotBody.HealInstant || spell == BotBody.HealInstantGroup) _bossHealsCast.Instant++;
            else if (spell == BotBody.HealBig) _bossHealsCast.Big++;
            else if (spell == BotBody.HealEfficient) _bossHealsCast.Efficient++;
            else if (spell == BotBody.HealGroup) _bossHealsCast.Group++;
            else if (spell == BotBody.HealOverTime) _bossHealsCast.OverTime++;
            else return;
            if (IsTankPatient(patient))
                _bossHealsCast.OnTanks++;
        }
    }
}
