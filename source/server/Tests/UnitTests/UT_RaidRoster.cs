using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-07 (relic raid, recruitment b): whole groups, the King's first, then the closest, until the target.</summary>
    [TestFixture]
    public class UT_RaidRoster
    {
        private static RaidRoster.Candidate C(string key, int size, double distance, bool king = false, bool busy = false) => new(key, size, distance, king, busy);

        // Owner 2026-12-08: the free groups come before the busy ones (fighting, in a siege or defense), which fill in only when needed.
        [Test]
        public void FreeGroupsComeBeforeBusyOnes()
        {
            var picked = RaidRoster.PickGroups(new[] { C("busy-near", 8, 10, busy: true), C("free-far", 8, 9000), C("king", 8, 50000, true, true),
                C("free-mid", 8, 2000), C("busy-mid", 8, 500, busy: true) }, 32, out int available);
            Assert.That(picked.Select(c => c.Key), Is.EqualTo(new[] { "king", "free-mid", "free-far", "busy-near" }));
            Assert.That(available, Is.EqualTo(40));
        }

        // Owner 2026-12-08: a raid keeps every assigned group, whatever happens to it, until it leaves its muster.
        [TestCase(true, false, true, true)]
        [TestCase(true, true, true, false)]
        [TestCase(false, false, true, false)]
        [TestCase(true, false, false, false)]
        public void ARaidKeepsItsGroupsUntilTheMarch(bool raidEvent, bool marching, bool assigned, bool kept) =>
            Assert.That(AutonomousRvrEventLayer.KeepsRaidForce(raidEvent, marching, assigned), Is.EqualTo(kept));

        [Test]
        public void TheKingsGroupComesFirstThenTheClosest()
        {
            var picked = RaidRoster.PickGroups(new[] { C("far", 8, 9000), C("near", 8, 100), C("king", 6, 50000, true), C("mid", 8, 2000) }, 20, out int available);
            Assert.That(picked.Select(c => c.Key), Is.EqualTo(new[] { "king", "near", "mid" }));
            Assert.That(available, Is.EqualTo(30));
        }

        [Test]
        public void GroupsAreNeverSplitSoTheTotalMayGoOver()
        {
            var candidates = Enumerable.Range(0, 13).Select(i => C($"g{i}", 7, i)).ToArray();
            var picked = RaidRoster.PickGroups(candidates, 80, out _);
            Assert.That(picked.Length, Is.EqualTo(12));
            Assert.That(picked.Sum(c => c.Size), Is.EqualTo(84));
        }

        [Test]
        public void TheTotalStopsAtTheFirstGroupThatReachesTheTarget()
        {
            var picked = RaidRoster.PickGroups(Enumerable.Range(0, 12).Select(i => C($"g{i}", 8, i)), 80, out _);
            Assert.That(picked.Length, Is.EqualTo(10));
            Assert.That(picked.Sum(c => c.Size), Is.EqualTo(80));
        }

        [Test]
        public void TooFewBotsGiveNoGroupsAndTheCount()
        {
            Assert.That(RaidRoster.PickGroups(new[] { C("a", 8, 1), C("b", 5, 2) }, 80, out int available), Is.Null);
            Assert.That(available, Is.EqualTo(13));
        }

        // Owner 2026-12-13: the groups left out stay in the same order, ready to replace one that cannot form up.
        [Test]
        public void TheGroupsAfterThePickedOnesAreKeptAsReserve()
        {
            var picked = RaidRoster.PickGroupsWithReserve(
                new[] { C("king", 8, 50000, true), C("near", 8, 100), C("mid", 8, 2000), C("far", 8, 9000) },
                24, out int available, out var reserve);
            Assert.That(picked.Select(c => c.Key), Is.EqualTo(new[] { "king", "near", "mid" }));
            Assert.That(reserve.Select(c => c.Key), Is.EqualTo(new[] { "far" }));
            Assert.That(available, Is.EqualTo(32));
        }

        [Test]
        public void TooFewBotsLeaveNoReserveWhenNothingIsPicked()
        {
            Assert.That(RaidRoster.PickGroupsWithReserve(new[] { C("a", 8, 1) }, 80, out int available, out var reserve),
                Is.Null);
            Assert.That(available, Is.EqualTo(8));
            Assert.That(reserve, Is.Empty);
        }

        [Test]
        public void ReservationsAreKeptPerGroupUntilDropped()
        {
            RaidRoster.ClearForTests();
            var group = (Group)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Group));
            RaidRoster.Reserve(group, "relic-1");
            Assert.That(RaidRoster.IsReserved(group), Is.True);
            Assert.That(RaidRoster.RaidOf(group), Is.EqualTo("relic-1"));
            Assert.That(RaidRoster.GroupsOf("relic-1"), Has.Length.EqualTo(1));
            Assert.That(RaidRoster.Drop(group), Is.True);
            Assert.That(RaidRoster.IsReserved(group), Is.False);
            Assert.That(RaidRoster.Drop(group), Is.False);
        }

        // Owner 2026-12-09: a group outside the muster's region is ranked by its distance to its realm's porter there,
        // its home frontier before an enemy frontier, and anywhere else last.
        [Test]
        public void RecruitPlaceRanksByRegionThenPorterDistance()
        {
            var muster = new Vector2(475835, 343661);
            var porter = new Vector2(584285, 477200);
            Assert.That(RaidRoster.RecruitPlace(200, new Vector2(475835, 344661), 200, muster, 1, true, null),
                Is.EqualTo((RaidRoster.TierMusterRegion, 1000d)));
            Assert.That(RaidRoster.RecruitPlace(1, new Vector2(584285, 477700), 200, muster, 1, true, porter),
                Is.EqualTo((RaidRoster.TierHomeFrontier, 500d)));
            Assert.That(RaidRoster.RecruitPlace(100, new Vector2(596364, 632509), 200, muster, 1, true, new Vector2(596364, 631509)),
                Is.EqualTo((RaidRoster.TierEnemyFrontier, 1000d)));
            Assert.That(RaidRoster.RecruitPlace(1, new Vector2(584285, 477700), 200, muster, 1, true, null).Tier,
                Is.EqualTo(RaidRoster.TierElsewhere));
            Assert.That(RaidRoster.RecruitPlace(10, new Vector2(1, 1), 200, muster, 1, false, porter).Tier,
                Is.EqualTo(RaidRoster.TierElsewhere));
        }

        [Test]
        public void HomeFrontierNearThePorterIsTakenBeforeAnEnemyFrontier()
        {
            var picked = RaidRoster.PickGroups(new[]
            {
                new RaidRoster.Candidate("odin", 8, 100, false, false, RaidRoster.TierEnemyFrontier),
                new RaidRoster.Candidate("elsewhere", 8, double.MaxValue, false, false, RaidRoster.TierElsewhere),
                new RaidRoster.Candidate("hadrian-far", 8, 20000, false, false, RaidRoster.TierHomeFrontier),
                new RaidRoster.Candidate("hadrian-near", 8, 300, false, false, RaidRoster.TierHomeFrontier),
                new RaidRoster.Candidate("emain", 8, 60000, false, false, RaidRoster.TierMusterRegion),
            }, 32, out _);
            Assert.That(picked.Select(c => c.Key), Is.EqualTo(new[] { "emain", "hadrian-near", "hadrian-far", "odin" }));
        }
    }
}
