using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-01: every battleground has a total realm point cap, expressed as a realm level:
    /// RR3L0 up to Murdaigean and RR4L0 up to level 49. At or above the cap no realm points are paid
    /// in that battleground; the base per-kill reward is unchanged.
    /// </summary>
    [TestFixture]
    public class UT_BattlegroundRealmPointCap
    {
        private static DbBattleground Battleground(byte maxLevel) => new() { MaxLevel = maxLevel };

        [Test]
        public void UpToMurdaigeanCapsAtRr3L0()
        {
            foreach (byte maxLevel in new byte[] { 15, 19, 20, 24, 25, 29 })
                Assert.That(BattlegroundRealmPointCap.CapRealmLevel(Battleground(maxLevel)), Is.EqualTo(20),
                    $"max level {maxLevel}");
        }

        [Test]
        public void UpToLevel49CapsAtRr4L0()
        {
            foreach (byte maxLevel in new byte[] { 30, 35, 45, 49 })
                Assert.That(BattlegroundRealmPointCap.CapRealmLevel(Battleground(maxLevel)), Is.EqualTo(30),
                    $"max level {maxLevel}");
        }

        [Test]
        public void AboveLevel49AndOutsideABattlegroundHaveNoCap()
        {
            Assert.That(BattlegroundRealmPointCap.CapRealmLevel(Battleground(50)), Is.Null);
            Assert.That(BattlegroundRealmPointCap.CapRealmLevel(null), Is.Null);
            Assert.That(BattlegroundRealmPointCap.IsAtCap(null, 50), Is.False);
        }

        [Test]
        public void TheCapIsReachedAtTheRealmLevelItself()
        {
            DbBattleground murdaigean = Battleground(29);
            Assert.That(BattlegroundRealmPointCap.IsAtCap(murdaigean, 19), Is.False);
            Assert.That(BattlegroundRealmPointCap.IsAtCap(murdaigean, 20), Is.True);

            DbBattleground cathal = Battleground(49);
            Assert.That(BattlegroundRealmPointCap.IsAtCap(cathal, 29), Is.False);
            Assert.That(BattlegroundRealmPointCap.IsAtCap(cathal, 30), Is.True);
        }

        [Test]
        public void TheCapsAreRr3L0AndRr4L0OnTheRealmPointTable()
        {
            Assert.That(AutonomousBotRealmPointRewards.RealmLevelFor(61_750), Is.EqualTo(20));
            Assert.That(AutonomousBotRealmPointRewards.RealmLevelFor(213_875), Is.EqualTo(30));
        }
    }
}
