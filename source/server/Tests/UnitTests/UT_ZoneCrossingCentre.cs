using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-22: a zone crossing prefers the middle half of the shared border; the outer quarters remain the fallback.</summary>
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
