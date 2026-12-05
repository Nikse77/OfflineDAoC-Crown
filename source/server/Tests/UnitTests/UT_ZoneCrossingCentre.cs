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

        [Test]
        public void EachWalkableGapUsesItsOwnCentralBand()
        {
            var crossings = new AutonomousZoneSeams.Crossing[18];
            for (int i = 0; i <= 8; i++)
            {
                crossings[i] = new AutonomousZoneSeams.Crossing(i * 125f, 0f, 0f, 1, 2);
                crossings[9 + i] = new AutonomousZoneSeams.Crossing(2_000f + i * 125f, 0f, 0f, 1, 2);
            }

            AutonomousZoneItinerary.SeamGap[] gaps = AutonomousZoneItinerary.BuildSeamGaps(crossings);

            Assert.That(gaps.Length, Is.EqualTo(2));
            Assert.That(gaps[0].Low, Is.EqualTo(0f));
            Assert.That(gaps[0].High, Is.EqualTo(1_000f));
            Assert.That(gaps[0].CentralLow, Is.EqualTo(250f));
            Assert.That(gaps[0].CentralHigh, Is.EqualTo(750f));
            Assert.That(gaps[1].CentralLow, Is.EqualTo(2_250f));
            Assert.That(gaps[1].CentralHigh, Is.EqualTo(2_750f));
            Assert.That(gaps[0].IsCentral(500f, 0f), Is.True);
            Assert.That(gaps[1].IsCentral(2_500f, 0f), Is.True);
            Assert.That(gaps[0].IsCentral(1_000f, 0f), Is.False,
                "the inner end of its own gap is outer even though the union band calls it central");

            AutonomousZoneItinerary.Edge union = Horizontal(4_000f);
            Assert.That(union.WithCentralBand(0f, 3_000f).IsCentral(new Vector3(1_000f, 0f, 0f)), Is.True,
                "the old union band is what the per-gap band replaces");
        }

        [Test]
        public void AShortSeamGapIsAllOuter()
        {
            var crossings = new[]
            {
                new AutonomousZoneSeams.Crossing(0f, 0f, 0f, 1, 2),
                new AutonomousZoneSeams.Crossing(100f, 0f, 0f, 1, 2),
                new AutonomousZoneSeams.Crossing(200f, 0f, 0f, 1, 2),
            };

            AutonomousZoneItinerary.SeamGap[] gaps = AutonomousZoneItinerary.BuildSeamGaps(crossings);

            Assert.That(gaps.Length, Is.EqualTo(1));
            Assert.That(gaps[0].HasCentralBand, Is.False);
            Assert.That(gaps[0].IsCentral(100f, 0f), Is.False);
        }

        [Test]
        public void TheNearestGapCentreWinsBetweenOuterCandidatesAtEightyThousandUnits()
        {
            var nearCentre = new AutonomousZoneItinerary.EdgeCandidate(
                default, true, false, false, true, true, 0f, 80_000f * 80_000f);
            var farCentre = new AutonomousZoneItinerary.EdgeCandidate(
                default, true, false, false, true, true, 80_000f, 1f);

            Assert.That(AutonomousZoneItinerary.CompareCandidates(nearCentre, farCentre), Is.LessThan(0),
                "the distance from the own gap centre is a key before the score, even at 80,000 units");
        }

        [Test]
        public void CentralCandidatesAreDecidedByScoreNotByGapCentreDistance()
        {
            var closerToCentre = new AutonomousZoneItinerary.EdgeCandidate(
                default, true, false, true, true, true, 0f, 100f);
            var betterScore = new AutonomousZoneItinerary.EdgeCandidate(
                default, true, false, true, true, true, 80_000f, 1f);

            Assert.That(AutonomousZoneItinerary.CompareCandidates(betterScore, closerToCentre), Is.LessThan(0),
                "among central candidates the score decides; the own-gap centre distance is not consulted");
        }

        [Test]
        public void AnOnMarginPickBeatsACloserOffMarginPick()
        {
            int compare = AutonomousZoneItinerary.ComparePick(
                centralA: false, onMarginA: true, hasGapA: true, gapDistanceA: 80_000f, scoreA: 1_000_000f,
                centralB: false, onMarginB: false, hasGapB: true, gapDistanceB: 0f, scoreB: 1f);

            Assert.That(compare, Is.LessThan(0),
                "the on-margin key comes before the own-gap centre distance");
        }
    }
}
