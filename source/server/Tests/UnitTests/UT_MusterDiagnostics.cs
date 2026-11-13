using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_MusterDiagnostics
    {
        [Test]
        public void AMemberThatNeverReportedIsNamedAsSuch()
        {
            string text = AutonomousRvrEventLayer.DescribeTravel(2851, ("albion-1", 0, double.PositiveInfinity, default, 0));
            Assert.That(text, Is.EqualTo("2851:never-reported"));
        }

        [Test]
        public void AMemberThatReportedShowsItsRegionPositionAndBestDistance()
        {
            string text = AutonomousRvrEventLayer.DescribeTravel(2896, ("albion-1", 0, 1234.7, new Vector3(600_100.4f, 355_200.9f, 3_700), 100));
            Assert.That(text, Is.EqualTo("2896:r100@600100,355200 best=1234"));
        }

        [Test]
        public void AMemberWithNoDistanceYetShowsNone()
        {
            string text = AutonomousRvrEventLayer.DescribeTravel(1, ("albion-1", 0, double.PositiveInfinity, new Vector3(5, 6, 7), 1));
            Assert.That(text, Is.EqualTo("1:r1@5,6 best=none"));
        }
    }
}
