using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-22: a zone crossing prefers the middle half of the shared border; the outer quarters remain the fallback.
    /// Owner 2026-12-03: with the seam file, the middle half is that of the walkable gap, not of the full shared rectangle.</summary>
    [TestFixture]
    public sealed class UT_ZoneCrossingCentre
    {
        private static AutonomousZoneItinerary.Edge Horizontal(float length) =>
            new(null, null, false, 0f, 0f, length, 1);

        [Test]
        public void TheCentralBandIsTheMiddleHalfWithTheCornerGuard()
        {
            AutonomousZoneItinerary.Edge edge = Horizontal(1000f);

            Assert.That(edge.CentralLow, Is.EqualTo(250f));
            Assert.That(edge.CentralHigh, Is.EqualTo(750f));
            Assert.That(edge.IsCentral(new Vector3(500f, 0f, 0f)), Is.True);
            Assert.That(edge.IsCentral(new Vector3(250f, 0f, 0f)), Is.True);
            Assert.That(edge.IsCentral(new Vector3(750f, 0f, 0f)), Is.True);
            Assert.That(edge.IsCentral(new Vector3(249f, 0f, 0f)), Is.False);
            Assert.That(edge.IsCentral(new Vector3(751f, 0f, 0f)), Is.False);
        }

        [Test]
        public void TheCentralHalfComesFromTheWalkableGapWhenTheSeamIsNarrower()
        {
            // Emain Macha > Breifine (owner 2026-12-03): the full shared edge is x 417,792..450,560,
            // but the listed crossings stop at x 441,760. The eastern low crossing at 440,544 was
            // being called central and used instead of the central pass near x 431,000.
            (float low, float high) = AutonomousZoneItinerary.CentralBand(417_888f, 441_760f);
            Assert.That(low, Is.EqualTo(423_856f));
            Assert.That(high, Is.EqualTo(435_792f));

            AutonomousZoneItinerary.Edge edge = Horizontal(32_768f);
            AutonomousZoneItinerary.Edge gap = edge.WithCentralBand(6_064f, 18_000f);

            Assert.That(edge.IsCentral(new Vector3(22_752f, 0f, 0f)), Is.True, "the full edge still calls 440,544 central");
            Assert.That(gap.IsCentral(new Vector3(22_752f, 0f, 0f)), Is.False, "the real gap calls it outer");
            Assert.That(gap.IsCentral(new Vector3(13_208f, 0f, 0f)), Is.True, "the pass at 431,000 stays central");
        }

        [Test]
        public void AtCentralClampsToTheMiddleHalfWhileAtKeepsTheOuterFallback()
        {
            AutonomousZoneItinerary.Edge edge = Horizontal(1000f);

            Assert.That(edge.At(0f, 0f).Inside.X, Is.EqualTo(96f));
            Assert.That(edge.At(4000f, 0f).Inside.X, Is.EqualTo(904f));
            Assert.That(edge.AtCentral(0f, 0f).Inside.X, Is.EqualTo(250f));
            Assert.That(edge.AtCentral(4000f, 0f).Inside.X, Is.EqualTo(750f));
        }

        [Test]
        public void AShortEdgeKeepsTheNinetySixUnitGuardInBothBands()
        {
            AutonomousZoneItinerary.Edge edge = Horizontal(256f);

            Assert.That(edge.CentralLow, Is.EqualTo(96f));
            Assert.That(edge.CentralHigh, Is.EqualTo(160f));
            Assert.That(edge.At(0f, 0f).Inside.X, Is.EqualTo(96f));
            Assert.That(edge.AtCentral(0f, 0f).Inside.X, Is.EqualTo(96f));
        }
    }
}
