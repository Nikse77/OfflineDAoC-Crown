using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Bots spread over a zone's camps instead of piling into one (AutonomousCampCompetition).</summary>
    [TestFixture]
    public class UT_CampCompetition
    {
        [Test]
        public void ACampIsCrowdedWhenItsBotsOutnumberHalfItsMonsters() => Assert.Multiple(() =>
        {
            Assert.That(AutonomousCampCompetition.Crowded(2, 1), Is.False, "two bots always fit");
            Assert.That(AutonomousCampCompetition.Crowded(5, 10), Is.False);
            Assert.That(AutonomousCampCompetition.Crowded(6, 10), Is.True);
            Assert.That(AutonomousCampCompetition.Pressure(6, 10), Is.LessThan(AutonomousCampCompetition.Pressure(6, 4)));
        });

        [Test]
        public void ASingleCampIsKeptWhateverItsCrowd() =>
            Assert.That(AutonomousCampCompetition.PreferQuiet(new[] { "only" }, id => id, _ => 1), Is.EqualTo(new[] { "only" }));
            // Owner 2026-11-22: a member of a PvE group counts at its leader's camp.
        [TestCase("camp-a", null, "camp-a")]       // not in a PvE group: its own camp
        [TestCase("camp-a", "", "camp-a")]         // the leader has no camp yet
        [TestCase("", "camp-b", "camp-b")]         // a member that never planned: the leader's camp
        [TestCase("old-camp", "camp-b", "camp-b")] // a member with a stale camp of its own: the leader's
        [TestCase("", null, "")]
        public void AMemberOfAPveGroupCountsAtItsLeadersCamp(string own, string leader, string expected) =>
            Assert.That(AutonomousCampCompetition.CampForCountPve(own, leader), Is.EqualTo(expected));
}
}
