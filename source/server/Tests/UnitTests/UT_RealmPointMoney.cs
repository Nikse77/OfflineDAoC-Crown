using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_RealmPointMoney
    {
        [Test]
        public void EveryRealmPointOfAKillComesWithOneHundredCopper()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousBotRealmPointRewards.CopperFor(1), Is.EqualTo(100));
                Assert.That(AutonomousBotRealmPointRewards.CopperFor(0), Is.EqualTo(0));
                Assert.That(AutonomousBotRealmPointRewards.CopperFor(-5), Is.EqualTo(0), "never takes money away");
            });
        }

        [Test]
        public void ASoloKillOfAnEqualLevelFiftyIsAboutNineGold()
        {
            int points = AutonomousBotRealmPointRewards.CalculateRealmPointReward(
                AutonomousBotRealmPointRewards.GetPlayerEquivalentRealmPointValue(50, 0), 0,
                AutonomousBotRealmPointRewards.GetPlayerEquivalentRealmPointValue(50, 0), 0, 1, 1, 1.0, true);
            Assert.That(points, Is.EqualTo(900));
            Assert.That(AutonomousBotRealmPointRewards.CopperFor(points), Is.EqualTo(90_000), "nine gold");
        }
    }
}
