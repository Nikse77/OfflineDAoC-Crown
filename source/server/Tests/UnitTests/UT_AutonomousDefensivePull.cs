using System.Numerics;
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [NonParallelizable]
    public class UT_AutonomousDefensivePull
    {
        private sealed class Actor : GameBot
        {
            private Actor() : base((OfflineWorldBotRecord)null) { }
            public bool Alive;
            public int PositionX = 0;
            public int Stops, Switches;
            public override bool IsAlive => Alive;
            public override int X => PositionX;
            public override int Y => 0;
            public override int Z => 0;
            public override void StopAttack() => Stops++;
            public override void SwitchWeapon(eActiveWeaponSlot slot) => Switches++;
        }
        private sealed class Enemy : GameNPC
        {
            public bool Alive;
            public int PositionX;
            public override bool IsAlive => Alive;
            public override int X => PositionX;
            public override int Y => 0;
            public override int Z => 0;
        }
        private sealed class Pet : IControlledBrain
        {
            public eWalkState WalkState => eWalkState.Follow;
            public eAggressionState AggressionState { get; set; }
            public GameNPC Body => null;
            public GameLiving Owner => null;
            public bool IsMainPet { get; set; }
            public void Attack(GameObject target) { }
            public void Disengage() { }
            public void CheckAggressionStateOnPlayerOrder() { }
            public void Follow(GameObject target) { }
            public void FollowOwner() { }
            public void Stay() { }
            public void ComeHere() { }
            public void Goto(GameObject target) { }
            public void UpdatePetWindow() { }
            public GamePlayer GetPlayerOwner() => null;
            public GameNPC GetNPCOwner() => null;
            public GameLiving GetLivingOwner() => null;
            public void SetAggressionState(eAggressionState state) => AggressionState = state;
        }

        [TestCase("near")]
        [TestCase("dead-member")]
        [TestCase("departed-member")]
        [TestCase("dead-target")]
        [TestCase("timeout")]
        [TestCase("disband")]
        [TestCase("other-attacker")]
        public void ActualWaitGateReleasesAndRestoresPetsAndWeapon(string reason)
        {
            using var server = new EpicTestServerScope();
            const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            Actor[] members = Enumerable.Range(0, 8).Select(_ =>
            {
                var actor = (Actor)RuntimeHelpers.GetUninitializedObject(typeof(Actor));
                actor.Alive = true;
                typeof(GameNPC).GetField("m_brains", hidden).SetValue(actor, new ArrayList());
                return actor;
            }).ToArray();
            var group = new Group(members[0]);
            foreach (Actor member in members) member.Group = group;
            var enemy = (Enemy)RuntimeHelpers.GetUninitializedObject(typeof(Enemy));
            enemy.Alive = true; enemy.PositionX = 1500; enemy.ObjectState = GameObject.eObjectState.Active;
            Type coordinator = typeof(AutonomousDefensivePull);
            object state = Activator.CreateInstance(coordinator.GetNestedType("State", BindingFlags.NonPublic));
            void Set(string name, object value) => state.GetType().GetField(name).SetValue(state, value);
            Set("Active", true); Set("Members", members); Set("Shooter", members[0]); Set("Target", enemy);
            Set("Until", GameLoop.GameLoopTime + 30_000);
            var pet = new Pet { AggressionState = eAggressionState.Passive };
            ((Dictionary<IControlledBrain, eAggressionState>)state.GetType().GetField("Pets").GetValue(state))
                .Add(pet, eAggressionState.Defensive);
            object states = coordinator.GetField("States", hidden).GetValue(null);
            object holding = coordinator.GetField("Holding", hidden).GetValue(null);
            states.GetType().GetMethod("Add").Invoke(states, new[] { group, state });
            foreach (Actor member in members) holding.GetType().GetMethod("Add").Invoke(holding, new[] { member, state });
            try
            {
                Assert.That(AutonomousDefensivePull.Hold(members[1]), Is.True, "Distant pull does not release followers");
                Assert.That(AutonomousDefensivePull.OwnsRangedPosition(members[0]), Is.True);
                switch (reason)
                {
                    case "near": enemy.PositionX = 399; break;
                    case "dead-member": members[5].Alive = false; break;
                    case "departed-member": members[5].Group = null; break;
                    case "dead-target": enemy.Alive = false; break;
                    case "timeout": Set("Until", GameLoop.GameLoopTime); break;
                    case "disband": AutonomousDefensivePull.Cancel(group); break;
                    case "other-attacker": AutonomousDefensivePull.OnThreat(members[1], members[7]); break;
                }
                Assert.That(AutonomousDefensivePull.Hold(members[1]), Is.False);
                Assert.That(AutonomousDefensivePull.OwnsRangedPosition(members[0]), Is.False);
                Assert.That(pet.AggressionState, Is.EqualTo(eAggressionState.Defensive));
                Assert.That(members[0].Switches, Is.EqualTo(1));
                AutonomousDefensivePull.Cancel(group);
                Assert.That(members[0].Switches, Is.EqualTo(1), "Cleanup is idempotent");
            }
            finally
            {
                AutonomousDefensivePull.Cancel(group);
                states.GetType().GetMethod("Remove", new[] { typeof(Group) }).Invoke(states, new[] { group });
            }
        }

        [TestCase(true, 8, true, true)]
        [TestCase(false, 8, true, false)]
        [TestCase(true, 7, true, true)]
        [TestCase(true, 8, false, true)]
        [TestCase(true, 3, false, true)]
        [TestCase(true, 2, false, false)]
        public void EveryPvePartyOfThreeOrMorePullsDefensively(bool pve, int size, bool fifty, bool expected) =>
            Assert.That(AutonomousDefensivePull.UsesDefensivePull(pve, size, fifty), Is.EqualTo(expected));

        [Test]
        public void FlyingHandoff_IsLimitedToUnreachableFlyersInDfOrEpicDungeons()
        {
            foreach (ushort region in new ushort[] { 249, 60, 160, 191 })
                Assert.That(AutonomousDefensivePull.IsScopedFlyingHandoff(
                    region, GameNPC.eFlags.FLYING, false, true), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousDefensivePull.IsScopedFlyingHandoff(
                    21, GameNPC.eFlags.FLYING, false, true), Is.False,
                    "Ordinary dungeons retain their existing pulls.");
                Assert.That(AutonomousDefensivePull.IsScopedFlyingHandoff(
                    249, 0, false, true), Is.False,
                    "Ground targets retain their designated puller.");
                Assert.That(AutonomousDefensivePull.IsScopedFlyingHandoff(
                    249, GameNPC.eFlags.FLYING, true, true), Is.False,
                    "A tank with a legal melee approach retains the pull.");
                Assert.That(AutonomousDefensivePull.IsScopedFlyingHandoff(
                    249, GameNPC.eFlags.FLYING, false, false), Is.False,
                    "Regrouping, dead, or unready parties cannot start a handoff.");
            });
        }

        [Test]
        public void FlyingHandoff_SelectsAnAvailableSpellInsteadOfHoldingForAnUnusableOne()
        {
            Spell longRange = new(new DbSpell
                { Type = "DirectDamage", Target = "Enemy", Damage = 100, Radius = 0, Range = 1800 }, 50);
            Spell fallback = new(new DbSpell
                { Type = "DirectDamage", Target = "Enemy", Damage = 60, Radius = 0, Range = 1500 }, 35);
            Spell[] spells = [longRange, fallback];
            Assert.That(AutonomousDefensivePull.IsPullSpell(fallback, 50), Is.True,
                $"Fallback data: level={fallback.Level}, type={fallback.SpellType}, range={fallback.Range}, radius={fallback.Radius}, damage={fallback.Damage}, instrument={fallback.NeedInstrument}");
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousDefensivePull.SelectReadyPullSpell(spells, 50, 20,
                    spell => ReferenceEquals(spell, longRange) ? 30 : 10, _ => 0), Is.SameAs(fallback),
                    "A lower-ranked learned spell is better than a selected spell with insufficient power.");
                Assert.That(AutonomousDefensivePull.SelectReadyPullSpell(spells, 50, 50,
                    _ => 10, spell => ReferenceEquals(spell, longRange) ? 1500 : 0), Is.SameAs(fallback),
                    "A disabled high-rank spell cannot stall an available party shooter.");
                Assert.That(AutonomousDefensivePull.SelectReadyPullSpell(spells, 50, 5,
                    _ => 10, _ => 0), Is.Null,
                    "No uncastable spell is treated as an available ranged handoff.");
            });
        }

        [TestCase("DirectDamage", 0, 1500, 50, true)]
        [TestCase("Lifedrain", 0, 1500, 50, true)]
        [TestCase("DamageOverTime", 0, 1500, 50, true)]
        [TestCase("DirectDamage", 350, 1500, 50, false)]
        [TestCase("DirectDamage", 0, 500, 50, false)]
        [TestCase("DirectDamage", 0, 1500, 51, false)]
        [TestCase("PetSpell", 0, 1500, 50, false)]
        [TestCase("Summon", 0, 1500, 50, false)]
        public void PullUsesALearnedLongRangeSingleTargetDamageAbility(string type, int radius, int range, int level, bool expected)
        {
            var spell = new Spell(new DbSpell { Type = type, Target = "Enemy", Damage = 100, Radius = radius, Range = range }, level);
            Assert.That(AutonomousDefensivePull.IsPullSpell(spell, 50), Is.EqualTo(expected));
        }

        [TestCase(1000, 0)]
        [TestCase(1600, 200)]
        [TestCase(1800, 400)]
        public void ShooterUsesOnlyShortConnectedApproachAndHasReturnRoute(int targetDistance, int advance)
        {
            var nav = new UT_RealmRaidFormation.Mesh();
            Vector3 origin = new(10000, 10000, 1000);
            Assert.That(AutonomousDefensivePull.TryFiringPoint(nav, UT_RealmRaidFormation.Zone(), origin,
                origin + new Vector3(targetDistance, 0, 0), 1500, out Vector3 point), Is.True);
            Assert.That(point.X - origin.X, Is.EqualTo(advance).Within(1));
        }

        [TestCase("wall")]
        [TestCase("island")]
        [TestCase("floor")]
        [TestCase("too-far")]
        public void UnsafeApproachNeverFallsBackToRunningIntoPack(string failure)
        {
            var nav = new UT_RealmRaidFormation.Mesh { Visible = failure != "wall", Connected = failure != "island",
                HeightOffset = failure == "floor" ? 500 : 0 };
            Vector3 origin = new(10000, 10000, 1000);
            Assert.That(AutonomousDefensivePull.TryFiringPoint(nav, UT_RealmRaidFormation.Zone(), origin,
                origin + new Vector3(failure == "too-far" ? 2000 : 1600, 0, 0), 1500, out _), Is.False);
        }

        // Owner 2026-11-18: the log of an unreachable pull names the check that failed.
        [TestCase("wall", 1600, "no line of sight")]
        [TestCase("too-far", 2000, "approach too long")]
        [TestCase("open", 1600, null)]
        public void TheFailedCheckOfAFiringPointIsNamed(string scene, int targetDistance, string expected)
        {
            var nav = new UT_RealmRaidFormation.Mesh { Visible = scene != "wall" };
            Vector3 origin = new(10000, 10000, 1000);
            Assert.That(AutonomousDefensivePull.FiringPointFailure(nav, UT_RealmRaidFormation.Zone(), origin,
                origin + new Vector3(targetDistance, 0, 0), 1500, out _), Is.EqualTo(expected));
        }

        [Test] public void NoNavmeshIsNamed() =>
            Assert.That(AutonomousDefensivePull.FiringPointFailure(null, null, Vector3.Zero, Vector3.UnitX * 1000, 1500, out _), Is.EqualTo("no navmesh"));

        // 2026-11-18 log: 18 of 26 failed pulls had the shooter standing 47-79 units short of the firing point, never within the 45 the test wanted.
        [TestCase(30f, 30f, false, true, 0L, false, true, TestName = "Within the arrival radius it has arrived, whatever else")]
        [TestCase(70f, 70f, true, false, 3000L, true, true, TestName = "Stopped 70 short, sent three seconds ago, in an ordinary attempt: arrived")]
        [TestCase(79f, 78f, true, true, 3000L, true, false, TestName = "Still walking: not arrived")]
        [TestCase(70f, 70f, true, false, 1000L, true, false, TestName = "Stopped a second after it was sent (the mover may not have started): not arrived")]
        [TestCase(200f, 199f, true, false, 3000L, true, false, TestName = "Stopped more than 150 units short: not arrived")]
        [TestCase(70f, 70f, false, false, 3000L, true, false, TestName = "A flying handoff or a companion's pull keeps the old test")]
        [TestCase(70f, 70f, true, false, 3000L, false, false, TestName = "It was never sent to the point: not arrived")]
        public void ASmallPullPartyShooterThatStoppedNearItsFiringPointHasArrived(float distance, float horizontal, bool ordinary, bool moving,
            long sincePathIssued, bool pathIssued, bool expected) =>
            Assert.That(AutonomousDefensivePull.HasArrived(distance, horizontal, ordinary, moving, sincePathIssued, pathIssued), Is.EqualTo(expected));

        [TestCase(true, false, 3000L, true, true, true, TestName = "Stopped far from the point, the monster in range and in sight: shoots from there")]
        [TestCase(true, false, 3000L, true, false, false, TestName = "Stopped far from the point but nothing to shoot at: not arrived")]
        [TestCase(true, true, 3000L, true, true, false, TestName = "Still walking: not arrived")]
        [TestCase(true, false, 1000L, true, true, false, TestName = "Stopped for less than two seconds: not arrived")]
        [TestCase(false, false, 3000L, true, true, false, TestName = "A flying handoff or a companion's pull keeps the old test")]
        [TestCase(true, false, 3000L, false, true, false, TestName = "Never sent to the point: not arrived")]
        public void AShooterThatStoppedFarFromItsPointShootsFromWhereItStandsOnlyWithAShot(bool ordinary, bool moving, long sincePathIssued,
            bool pathIssued, bool canShootHere, bool expected) =>
            Assert.That(AutonomousDefensivePull.HasArrived(300f, 260f, ordinary, moving, sincePathIssued, pathIssued, canShootHere), Is.EqualTo(expected));

        // 2026-11-18 log: a party's puller tried the same monster 30 times in two hours, the walk finding no path to it every time.
        [Test] public void AMonsterTheWalkFoundNoPathToIsSetAsideMuchLongerThanOtherFailedPulls()
        {
            Assert.That(SavageBotCombatPolicy.FailedPullRetryMilliseconds(false), Is.EqualTo(SavageBotCombatPolicy.FailedMeleePullRetryMilliseconds).And.EqualTo(90_000),
                "the ordinary retry is unchanged");
            Assert.That(SavageBotCombatPolicy.FailedPullRetryMilliseconds(true), Is.EqualTo(900_000));
        }

        [Test] public void ANewFiringPointLiesFarEnoughThatTheMonsterIsInsideTheRange()
        {
            Assert.That(AutonomousDefensivePull.ReplanAdvance(1200, 1083), Is.EqualTo(1200 - (1083 - 160f)).Within(0.01), "the monster 160 units inside the range");
            Assert.That(AutonomousDefensivePull.ReplanAdvance(900, 1083), Is.EqualTo(0f), "already inside: no advance");
            Assert.That(AutonomousDefensivePull.ReplanAdvance(1500, 1083), Is.Null, "too far for a short approach");
        }
    }
}
