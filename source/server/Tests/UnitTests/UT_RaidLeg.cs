using DOL.GS;
using NUnit.Framework;
using static DOL.GS.AutonomousRvrEventLayer;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-07 (relic raid, C4d): a muster leg counts a bot within 600 of its point, a march leg arrives within 1,500.</summary>
    [TestFixture]
    public class UT_RaidLeg
    {
        [TestCase(true, 600f, RaidLegKind.Muster, true)]
        [TestCase(true, 601f, RaidLegKind.Muster, false)]
        [TestCase(true, 1_500f, RaidLegKind.March, true)]
        [TestCase(true, 1_501f, RaidLegKind.March, false)]
        [TestCase(false, 0f, RaidLegKind.Muster, false)]
        [TestCase(false, 0f, RaidLegKind.March, false)]
        public void AtTheLeg(bool sameRegion, float distance, RaidLegKind kind, bool expected) =>
            Assert.That(IsAtRaidLeg(sameRegion, distance, kind), Is.EqualTo(expected));
    }
}
