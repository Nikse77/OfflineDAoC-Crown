using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.GS;

namespace DOL.AI.Brain
{
    public partial class BotBrain
    {
        private bool _walkingToStation;

        /// <summary>Set while a support healer is hit in melee: only an instant heal may go off (a cast would be interrupted).</summary>
        private bool _healsInstantOnly;

        /// <summary>True while a support healer walks to its place in the party; the controller does not stop that walk.</summary>
        public bool WalkingToStation => _walkingToStation;

        /// <summary>The support healers (Cleric, Druid, Healer) of an autonomous gamebot party play by BotHealerStation; a companion's do not.</summary>
        private bool UsesHealerStation => BotBody?.IsAutonomousWorldBot == true && !BotBody.IsPlayerLedGroup;

        /// <summary>Owner 2026-11-20: the companions of a player's group play the fight on the station and top up a quiet party too, as the gamebots do.</summary>
        private bool UsesStationInFight => UsesHealerStation || BotBody?.IsPlayerLedGroup == true;

        /// <summary>A group member in heal reach that CheckHeals would heal now (below 65%, or 80% for a healing class).</summary>
        private bool SomeoneNeedsHealing() =>
            Body.Group?.GetMembersInTheGroup().Any(member => member.IsAlive && InSupportReach(member) &&
                member.HealthPercent < (IsHealer ? 80 : 65)) == true;

        /// <summary>The enemy that hit this healer in the last seconds and is within its melee reach, or null.</summary>
        private GameLiving MeleeAttackerOfSupport() =>
            RecentDirectAttacker() is { } attacker && Body.IsWithinRadius(attacker, Body.MeleeAttackRange + 35) ? attacker : null;

        /// <summary>
        /// Owner 2026-11-17, one turn of a support healer in an autonomous party. Hit in melee: it heals only with an instant spell, and
        /// when none goes off it draws the weapon against the attacker (it cannot cast anything else). Not hit: the weapon is away, the heals
        /// come first (an offensive cast in progress is cut for them), then the control and buff casts it already had, then the offensive
        /// spells while its mana is above the reserve and nobody needs healing, and otherwise its place in the party.
        /// </summary>
        private void PerformStationSupport()
        {
            GameLiving meleeAttacker = MeleeAttackerOfSupport();
            if (meleeAttacker == null)
                Body.StopAttack();
            if (!UsesDefensiveOnlyPet) Body.ControlledBrain?.Disengage();

            if (meleeAttacker != null)
            {
                if (Body.IsCasting && Body.castingComponent?.SpellHandler?.Spell is { IsHealing: false })
                    Body.StopCurrentSpellcast();
                _healsInstantOnly = true;
                bool healed;
                try { healed = CheckHeals(); }
                finally { _healsInstantOnly = false; }
                if (!BotHealerStation.DrawsWeapon(true, healed))
                    return;
                StopWalkingToStation();
                Body.TargetObject = meleeAttacker;
                SwitchToUsableMeleeWeapon();
                if (!Body.attackComponent.AttackState)
                    Body.StartAttack(meleeAttacker);
                return;
            }

            // Owner 2026-11-17: a heal needs the healer standing (a step interrupts the cast): it stops its walk to the station first,
            // and does not start one while somebody needs healing (CheckHeals walks to a member out of its reach by itself).
            bool needsHealing = SomeoneNeedsHealing();
            if (needsHealing)
                StopWalkingToStation();
            if (needsHealing && Body.IsCasting && Body.castingComponent?.SpellHandler?.Spell is { IsHarmful: true } casting &&
                !IsAddControlSpell(casting))
                Body.StopCurrentSpellcast();

            if (CheckHeals() || TryPvpCrowdControl() || TryPveAddControl() || TryGroupCelerity())
                return;
            if (CheckSpells(eCheckSpellType.Defensive) || Body.IsCasting)
                return;

            if (needsHealing)
                return;

            // The walk to the station ends first; the offensive spells are cast standing.
            if (!_walkingToStation && BotHealerStation.MayCastOffense(Body.ManaPercent) &&
                Body.TargetObject is GameLiving { IsAlive: true } && CheckSpells(eCheckSpellType.Offensive))
                return;

            MoveToStation();
        }

        /// <summary>
        /// Owner 2026-11-17: a support healer that stands still (it is not buffing, nobody in its party fights) heals every member below
        /// 99%, not only those below 65%. Called by the idle state after the buffs (the companions of a player's group too, owner 2026-11-20),
        /// and (same day) by the controller's hold of a frontier party before a new pull, which returns before the idle state ever runs.
        /// True when it cast a heal.
        /// </summary>
        public bool TopUpQuietParty()
        {
            if (!UsesStationInFight || !BotPartyRoles.IsSupport(BotBody) || Body.IsMoving || Body.IsCasting ||
                Body.Group is not Group group || group.GetMembersInTheGroup().Any(member => member.IsAlive && member.InCombat))
                return false;
            AlreadyCheckedHeals = false;
            return CheckHeals(topUp: true);
        }

        /// <summary>The place of the enemy this healer faces (its target when it is hostile, else the nearest on its aggro list), or null.</summary>
        private Vector3? NearestFoePosition()
        {
            GameLiving foe = Body.TargetObject is GameLiving { IsAlive: true } target && target.Realm != Body.Realm ? target
                : AggroList.Keys.Where(candidate => candidate.IsAlive).OrderBy(candidate => Body.GetDistanceTo(candidate)).FirstOrDefault();
            return foe == null ? null : new Vector3(foe.X, foe.Y, foe.Z);
        }

        /// <summary>
        /// Owner 2026-11-20: walks to its ring (1,500 units, plus or minus 250, from the middle of the party's core) when it is outside it or a
        /// member is out of heal reach; stops as soon as it is inside it.
        /// </summary>
        private void MoveToStation()
        {
            List<Vector3> members = Body.Group?.GetMembersInTheGroup()
                .Where(member => member != Body && member.IsAlive && member.CurrentRegionID == Body.CurrentRegionID)
                .Select(member => new Vector3(member.X, member.Y, member.Z)).ToList();
            Vector3 me = new(Body.X, Body.Y, Body.Z);
            if (members == null || BotHealerStation.Station(members, me) is not { } middle)
            {
                StopWalkingToStation();
                return;
            }
            if (_walkingToStation ? BotHealerStation.Arrived(me, middle, members) : !BotHealerStation.MustMove(me, middle, members))
            {
                StopWalkingToStation();
                return;
            }
            _walkingToStation = true;
            BotBody.WalkTo(BotHealerStation.Spot(middle, me, NearestFoePosition()), BotBody.MaxSpeed);
        }

        private void StopWalkingToStation()
        {
            if (!_walkingToStation) return;
            _walkingToStation = false;
            Body.StopMovingOnPath();
            Body.StopMoving();
        }
    }
}
