using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-22: a PvE group wiped out in the frontier chooses its next camps outside it.</summary>
    [TestFixture]
    public class UT_AutonomousFrontierCampPolicy
    {
        [TestCase(true, false, true, TestName = "A camp on the frontier maps")]
        [TestCase(true, true, false, TestName = "Darkness Falls and the other frontier dungeons do not count")]
        [TestCase(false, false, false, TestName = "A camp in the realm's own lands")]
        [TestCase(false, true, false, TestName = "An ordinary dungeon")]
        public void OnlyTheFrontierMapsCount(bool isFrontier, bool isDungeon, bool expected) =>
            Assert.That(AutonomousFrontierCampPolicy.IsOutdoorFrontierCamp(isFrontier, isDungeon), Is.EqualTo(expected));

        [Test]
        public void CampsOutsideTheFrontierAreTakenWhenThereIsOne() =>
            Assert.That(AutonomousFrontierCampPolicy.OutsideFrontierFirst(new[] { "F1", "Avalon", "F2" }, camp => camp[0] == 'F'),
                Is.EqualTo(new[] { "Avalon" }));

        [Test]
        public void WithNothingOutsideTheFrontierStays() =>
            Assert.That(AutonomousFrontierCampPolicy.OutsideFrontierFirst(new[] { "F1", "F2" }, camp => camp[0] == 'F'),
                Is.EqualTo(new[] { "F1", "F2" }));

        [Test]
        public void NoCampAtAllStaysEmpty() =>
            Assert.That(AutonomousFrontierCampPolicy.OutsideFrontierFirst(System.Array.Empty<string>(), _ => true), Is.Empty);
    }
}
