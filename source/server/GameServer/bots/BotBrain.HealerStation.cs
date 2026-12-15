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

        /// <summary>
        /// Owner 2026-11-21: the healer stands close (<see cref="BotHealerStation.StationDistancePve"/>) in a PvE zone: a gamebot of a PvE group
        /// objective, a companion outside the 12 frontier zones. Every other bot (RvR, battlegrounds) keeps the ring of 600.
        /// </summary>
        private bool StationIsPve => BotBody.IsPlayerLedGroup
            ? Body.CurrentZone is { } zone && !AutonomousFrontierRelease.IsFrontierZone(Body.CurrentRegionID, zone.ID)
            : AutonomousObjectiveAssignments.Is(BotBody, eAutonomousObjectiveKind.GroupPve);

        /// <summary>Owner 2026-11-20: the companions of a player's group play the fight on the station and top up a quiet party too, as the gamebots do.</summary>
        private bool UsesStationInFight => UsesHealerStation || BotBody?.IsPlayerLedGroup == true;

        /// <summary>A living group member in heal reach, or the healer itself, that CheckHeals would heal now
        /// (below 65%, or 80% for a healing class).</summary>
        private bool SomeoneNeedsHealing() =>
            Body.HealthPercent < (IsHealer ? 80 : 65) ||
            Body.Group?.GetMembersInTheGroup().Any(member => member.IsAlive && InSupportReach(member) &&
                member.HealthPercent < (IsHealer ? 80 : 65)) == true;

        /// <summary>
        /// Owner 2026-11-29: a heal never cancels a resurrection already in progress. Only an instant
        /// heal may go off during the cast, because it does not stop the spell; a cast-time heal waits.
        /// </summary>
        private bool TryInstantHealDuringResurrection()
        {
            Spell instant = CheckHealSpell(BotBody.HealInstant) ? BotBody.HealInstant :
                CheckHealSpell(BotBody.HealInstantGroup) ? BotBody.HealInstantGroup : null;
            if (instant == null) return false;
            int range = BotBody.castingComponent.CalculateSpellRange(instant);
            int threshold = IsHealer ? 80 : 65;
            GameLiving target = null;
            void Consider(GameLiving member)
            {
                if (member?.IsAlive == true && InSupportReach(member) && member.HealthPercent < threshold &&
                    Body.IsWithinRadius(member, range) && PrefersHealTarget(member, target))
                    target = member;
            }
            Consider(Body);
            if (Body.Group is Group group)
                foreach (GameLiving member in group.GetMembersInTheGroup()) Consider(member);
            if (target == null) return false;
            GameObject previous = Body.TargetObject;
            Body.TargetObject = target;
            bool started = Body.CastSpell(instant, m_mobSpellLine, false);
            Body.TargetObject = previous;
            return started;
        }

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
            if (meleeAttacker == null ||
                AutonomousPetTargeting.IsPlayerPet(meleeAttacker) && _meleePetControlTarget != meleeAttacker)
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
                // Owner 2026-11-25 (rule 2): a player's or bot's pet that hits the healer is controlled or ignored, never traded
                // blows with; only the necromancer's servant (not a pet) is answered with the weapon like any other attacker.
                if (AutonomousPetTargeting.IsPlayerPet(meleeAttacker))
                {
                    if (TryPvpCrowdControl() || TryStartMeleePetControl())
                        return;
                }
                else
                {
                    // Owner 2026-12-15 (BossFightTactics): never against an epic boss.
                    if (!BotHealerStation.DrawsWeapon(true, healed) || RefusesMeleeInBossFight(meleeAttacker))
                        return;
                    StopWalkingToStation();
                    Body.TargetObject = meleeAttacker;
                    SwitchToUsableMeleeWeapon();
                    if (!Body.attackComponent.AttackState)
                        Body.StartAttack(meleeAttacker);
                    return;
                }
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

            // Owner 2026-11-29: a quiet party is topped up to 99% also while the healer
            // stands at its station in the aggro state (an enemy may be visible without
            // anybody fighting); the idle state alone rarely runs during a frontier event.
            if (TopUpQuietParty())
                return;

            // The walk to the station ends first; the offensive spells are cast standing.
            // Owner 2026-12-15 (BossFightTactics): a main healer against an epic boss keeps its mana for the heals.
            if (!_walkingToStation && !BossFightTanksFirst && BotHealerStation.MayCastOffense(Body.ManaPercent) &&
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
            if (!UsesStationInFight || !BotPartyRoles.IsSupport(BotBody) || BotBody.IsRecoveryResting ||
                Body.IsMoving || Body.IsCasting ||
                Body.Group is not Group group || group.GetMembersInTheGroup().Any(member => member.IsAlive && member.InCombat))
                return false;
            AlreadyCheckedHeals = false;
            return CheckHeals(topUp: true);
        }

        /// <summary>The direction on the ground opposite to where a living faces: 1 unit long.</summary>
        private static Vector2 BehindOf(GameLiving living)
        {
            Point2D back = living.GetPointFromHeading((ushort)((living.Heading + 2048) & 0xFFF), 1_000);
            return Vector2.Normalize(new Vector2(back.X - living.X, back.Y - living.Y));
        }

        /// <summary>
        /// Owner 2026-11-20: the direction behind the group, from both where the group's leader faces (the player for a companion, when it is in
        /// this region) and where the healer itself faces: the two backs added; when they cancel out, the healer's own.
        /// </summary>
        private Vector2 BehindTheGroup()
        {
            Vector2 own = BehindOf(Body);
            GameLiving leader = Body.Group?.LivingLeader;
            if (leader == null || leader == Body || leader.CurrentRegionID != Body.CurrentRegionID)
                return own;
            Vector2 both = own + BehindOf(leader);
            return both.Length() < 0.1f ? own : both;
        }

        /// <summary>
        /// Owner 2026-11-20: the enemies the party fights, as places: this healer's target and aggro list and the target of every member of its
        /// group (the player's target tells a companion where the fight begins), those it may attack, alive, in its region, within 6,000 units.
        /// </summary>
        private List<Vector3> FoePositions()
        {
            var foes = new HashSet<GameLiving>();
            void Add(GameObject candidate)
            {
                if (candidate is GameLiving { IsAlive: true } living && living != Body && living.CurrentRegionID == Body.CurrentRegionID &&
                    Body.IsWithinRadius(living, 6_000) && GameServer.ServerRules.IsAllowedToAttack(Body, living, true))
                    foes.Add(living);
            }

            Add(Body.TargetObject);
            foreach (GameLiving key in AggroList.Keys)
                Add(key);
            if (Body.Group != null)
                foreach (GameLiving member in Body.Group.GetMembersInTheGroup())
                    Add(member.TargetObject);
            return foes.Select(foe => new Vector3(foe.X, foe.Y, foe.Z)).ToList();
        }

        /// <summary>
        /// Owner 2026-11-20: walks to its ring (600 units, plus or minus 100, from the middle of the party's core) when it is outside it or a
        /// member is out of heal reach; stops as soon as it is inside it.
        /// </summary>
        private void MoveToStation()
        {
            List<Vector3> members = Body.Group?.GetMembersInTheGroup()
                .Where(member => member != Body && member.IsAlive && member.CurrentRegionID == Body.CurrentRegionID)
                .Select(member => new Vector3(member.X, member.Y, member.Z)).ToList();
            Vector3 me = new(Body.X, Body.Y, Body.Z);
            // The companions of a player's group gather around the player (the anchor of the core), not around the biggest cluster.
            GamePlayer player = BotBody.IsPlayerLedGroup ? AssistedPlayer : null;
            Vector3? anchor = player is { IsAlive: true } && player.CurrentRegionID == Body.CurrentRegionID
                ? new Vector3(player.X, player.Y, player.Z) : null;
            if (members == null || BotHealerStation.Station(members, me, anchor) is not { } middle)
            {
                StopWalkingToStation();
                return;
            }
            bool pve = StationIsPve;
            int distance = pve ? BotHealerStation.StationDistancePve : BotHealerStation.StationDistance;
            int margin = pve ? BotHealerStation.StationMarginPve : BotHealerStation.StationMargin;
            if (_walkingToStation ? BotHealerStation.Arrived(me, middle, members, distance, margin) : !BotHealerStation.MustMove(me, middle, members, distance, margin))
            {
                StopWalkingToStation();
                return;
            }
            _walkingToStation = true;
            BotBody.WalkTo(OnTheFloor(BotHealerStation.Spot(middle, me, FoePositions(), BehindTheGroup(), distance)), BotBody.MaxSpeed);
        }

        /// <summary>
        /// Owner 2026-11-20: the spot of the ring is put on the mesh floor under it (it had the height of the party, not the ground's). With no
        /// mesh or no floor within 400 units of it, the spot is left as it was.
        /// </summary>
        private Vector3 OnTheFloor(Vector3 spot)
        {
            Zone zone = Body.CurrentRegion?.GetZone((int)spot.X, (int)spot.Y);
            IPathfindingMgr nav = PathfindingProvider.Instance;
            if (zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone))
                return spot;
            return nav.GetClosestPoint(zone, spot, 400, 400, 1_500, nav.DefaultFilters) ?? spot;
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
