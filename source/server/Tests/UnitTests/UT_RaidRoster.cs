using System.Linq;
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
    }
}
