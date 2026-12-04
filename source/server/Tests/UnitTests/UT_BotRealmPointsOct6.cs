using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Gamebots' realm rank follows their realm points, with the player table.</summary>
    [TestFixture]
    public class UT_BotRealmPointsOct6
    {
        [Test]
        public void RealmLevelFollowsThePlayerTable()
        {
            long[] table = GamePlayer.REALMPOINTS_FOR_LEVEL;
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousBotRealmPointRewards.RealmLevelFor(0), Is.EqualTo(0));
                Assert.That(AutonomousBotRealmPointRewards.RealmLevelFor(table[2]), Is.EqualTo(2));
                Assert.That(AutonomousBotRealmPointRewards.RealmLevelFor(table[10]), Is.EqualTo(10));
                Assert.That(AutonomousBotRealmPointRewards.RealmLevelFor(table[10] - 1), Is.EqualTo(9));
                Assert.That(AutonomousBotRealmPointRewards.RealmLevelFor(long.MaxValue), Is.EqualTo(table.Length - 1));
            });
        }

        [Test]
        public void ABotsShareFollowsThePlayerFormula() =>
            Assert.That(AutonomousBotRealmPointRewards.CalculateRealmPointReward(900, 0, 900, 0, 1, 1, 1.0, true), Is.EqualTo(900));

        [Test]
        public void RealmPointRateStartsAt3L0AndOnlyReduces()
        {
            Assert.Multiple(() =>
            {
                Assert.That(GameBot.Rr3L0RealmLevel, Is.EqualTo(20), "3L0 is realm level 20");
                Assert.That(GameBot.ApplyRr3RealmPointRate(100, 19, 0.25), Is.EqualTo(100),
                    "2L9 keeps the full gain");
                Assert.That(GameBot.ApplyRr3RealmPointRate(100, 20, 0.25), Is.EqualTo(25),
                    "3L0 gains one quarter");
                Assert.That(GameBot.ApplyRr3RealmPointRate(100, 30, 0.25), Is.EqualTo(25),
                    "4L0 keeps the reduction");
                Assert.That(GameBot.ApplyRr3RealmPointRate(100, 20, 1.0), Is.EqualTo(100),
                    "1.0 leaves the gain unchanged");
                Assert.That(GameBot.ApplyRr3RealmPointRate(100, 20, 0.0), Is.EqualTo(0),
                    "0.0 pays nothing");
                Assert.That(GameBot.ApplyRr3RealmPointRate(3, 20, 0.25), Is.EqualTo(0),
                    "the result is floored");
                Assert.That(GameBot.ApplyRr3RealmPointRate(100, 20, 2.0), Is.EqualTo(100),
                    "the rate is clamped to 1.0");
            });
        }
    }
}
