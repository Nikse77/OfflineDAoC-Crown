using System.Numerics;
using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-05: a group member that has fallen behind its leader runs a flat 20% faster until it is back,
    /// only while it follows the leader; the bonus ends at once on anything that stops the follow, and the leader
    /// never gets it, so the group keeps the leader's speed.
    /// </summary>
    [TestFixture]
    public class UT_MemberCatchUp
    {
        // GameObject's static constructor reads the quest cache; give it the empty test database.
        private EpicTestServerScope _server;

        [SetUp]
        public void SetUp() => _server = new EpicTestServerScope();

        [TearDown]
        public void TearDown() => _server?.Dispose();

        [TestCase(151f, 1.20f, TestName = "Behind its slot: flat 20%")]
        [TestCase(5_000f, 1.20f, TestName = "Far behind: still flat 20%, no ramp")]
        [TestCase(150f, 1f, TestName = "At the threshold: no bonus")]
        [TestCase(0f, 1f, TestName = "On its slot: no bonus")]
        public void AFollowingMemberGetsAFlatBonusOnlyWhenBehind(float distance, float factor)
        {
            Assert.That(AutonomousGroupPace.MemberSpeedFactor(true, false, distance), Is.EqualTo(factor).Within(0.0001f));
        }

        [Test]
        public void NoBonusWithoutTheFollowOrWhenBlocked()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousGroupPace.MemberSpeedFactor(false, false, 5_000f), Is.EqualTo(1f),
                    "not following its leader");
                Assert.That(AutonomousGroupPace.MemberSpeedFactor(true, true, 5_000f), Is.EqualTo(1f),
                    "following but blocked");
            });
        }

        private static bool Blocked(bool alive = true, bool inCombat = false, bool attacking = false, bool casting = false,
            bool stableRoute = false, bool leaderAlive = true, bool sameRegion = true, bool sameGroup = true,
            bool isGroupLeader = false, bool siegeOperator = false) =>
            AutonomousGroupPace.MemberCatchUpBlocked(alive, inCombat, attacking, casting, stableRoute, leaderAlive,
                sameRegion, sameGroup, isGroupLeader, siegeOperator);

        [Test]
        public void EveryEventThatStopsTheFollowBlocksTheBonus()
        {
            Assert.Multiple(() =>
            {
                Assert.That(Blocked(), Is.False, "a plain member walking behind its leader");
                Assert.That(Blocked(alive: false), Is.True, "dead");
                Assert.That(Blocked(inCombat: true), Is.True, "in combat");
                Assert.That(Blocked(attacking: true), Is.True, "attacking");
                Assert.That(Blocked(casting: true), Is.True, "casting");
                Assert.That(Blocked(stableRoute: true), Is.True, "on a stable route");
                Assert.That(Blocked(leaderAlive: false), Is.True, "the leader is dead");
                Assert.That(Blocked(sameRegion: false), Is.True, "the leader is in another region");
                Assert.That(Blocked(sameGroup: false), Is.True, "no longer in the leader's group");
                Assert.That(Blocked(isGroupLeader: true), Is.True, "the bot leads the group: the group keeps its speed");
                Assert.That(Blocked(siegeOperator: true), Is.True, "working a siege engine");
            });
        }

        private static GameBot Bot() => (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));

        [Test]
        public void ABotWithoutAMemberFollowKeepsItsSpeed()
        {
            Assert.That(AutonomousGroupPace.Apply(null, 200), Is.EqualTo(200));
            Assert.That(AutonomousGroupPace.Apply(Bot(), 200), Is.EqualTo(200));
        }

        [Test]
        public void TheLeaderNeverStartsAMemberFollow()
        {
            GameBot leader = Bot();
            AutonomousGroupPace.BeginMemberChase(leader, leader, Vector3.Zero);
            Assert.That(AutonomousGroupPace.HasMemberChase(leader), Is.False);
            Assert.That(AutonomousGroupPace.Apply(leader, 200), Is.EqualTo(200));
        }

        [Test]
        public void AnEndedFollowGivesNoBonusAtOnce()
        {
            GameBot member = Bot(), leader = Bot();
            AutonomousGroupPace.BeginMemberChase(member, leader, Vector3.Zero);
            AutonomousGroupPace.EndMemberChase(member);
            Assert.That(AutonomousGroupPace.HasMemberChase(member), Is.True,
                "the record stays so the mover re-checks a boosted speed");
            Assert.That(AutonomousGroupPace.Apply(member, 200), Is.EqualTo(200));
        }

        [Test]
        public void ReleasingTheFollowDuringTheFollowsOwnOrderKeepsIt()
        {
            GameBot member = Bot(), leader = Bot();
            AutonomousGroupPace.BeginMemberChase(member, leader, Vector3.Zero);
            AutonomousGroupPace.EndMemberChaseUnlessPending(member);
            Assert.That(AutonomousGroupPace.HasMemberChase(member), Is.True);
            AutonomousGroupPace.ConfirmMemberChase(member, false);
            AutonomousGroupPace.EndMemberChaseUnlessPending(member);
            Assert.That(AutonomousGroupPace.Apply(member, 200), Is.EqualTo(200), "another order ends it");
        }

        [Test]
        public void AMemberWalkingAnOrderTheFollowDidNotGiveGetsNoBonus()
        {
            GameBot member = Bot(), leader = Bot();
            AutonomousGroupPace.BeginMemberChase(member, leader, Vector3.Zero);
            // No follow order this turn and none before: the current movement belongs to another task.
            AutonomousGroupPace.ConfirmMemberChase(member, false);
            Assert.That(AutonomousGroupPace.Apply(member, 200), Is.EqualTo(200));
        }
    }
}
