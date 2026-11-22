using System.Linq;
using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-15: the middle-speed selector kept from the Quartermaster's former one-hand weapon stock.</summary>
    [TestFixture]
    public class UT_QuartermasterMiddleSpeed
    {
        private static DbItemTemplate[] Speeds(params int[] speeds) =>
            speeds.Select(speed => new DbItemTemplate { SPD_ABS = speed }).ToArray();

        [Test]
        public void TheMiddleIsTheSpeedNearestToTheMeanOfTheFastestAndTheSlowest()
        {
            DbItemTemplate[] bySpeed = Speeds(24, 31, 34, 40, 42);
            Assert.That(RealmQuartermaster.MiddleSpeed(bySpeed).SPD_ABS, Is.EqualTo(34), "mean 33: 34 is nearest");
        }

        [Test]
        public void ThreeSpeedsGiveTheOneInTheMiddle()
        {
            Assert.That(RealmQuartermaster.MiddleSpeed(Speeds(28, 40, 42)).SPD_ABS, Is.EqualTo(40));
        }

        [TestCase(new int[0])]
        [TestCase(new[] { 34 })]
        [TestCase(new[] { 34, 42 })]
        public void WithoutASpeedBetweenTheFastestAndTheSlowestThereIsNoMiddle(int[] speeds)
        {
            Assert.That(RealmQuartermaster.MiddleSpeed(Speeds(speeds)), Is.Null);
        }
    }
}
