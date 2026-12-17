using DOL.AI.Brain;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-17: an RvR tank protects casters, healers and players first, melee threats first, then assists.</summary>
    [TestFixture]
    public class UT_RvrTankProtection
    {
        [Test]
        public void OnlyCastersHealersAndPlayersAreProtected()
        {
            Assert.Multiple(() =>
            {
                Assert.That(BotBrain.IsRvrProtectedVictim(true, false, false), Is.True, "a player");
                Assert.That(BotBrain.IsRvrProtectedVictim(false, true, false), Is.True, "a healer");
                Assert.That(BotBrain.IsRvrProtectedVictim(false, false, true), Is.True, "a caster");
                Assert.That(BotBrain.IsRvrProtectedVictim(false, false, false), Is.False, "another melee member is not");
            });
        }

        [Test]
        public void MeleeContactComesBeforeClosingAndRanged()
        {
            Assert.Multiple(() =>
            {
                Assert.That(BotBrain.RvrThreatRank(200, 250, 1800), Is.EqualTo(0), "in melee reach, however far from the tank");
                Assert.That(BotBrain.RvrThreatRank(450, 250, 1800), Is.EqualTo(1), "closing within 500");
                Assert.That(BotBrain.RvrThreatRank(1200, 250, 900), Is.EqualTo(2), "ranged, near the tank");
                Assert.That(BotBrain.RvrThreatRank(1200, 250, 1100), Is.EqualTo(BotBrain.RvrNoThreat),
                    "ranged and far from the tank: not peeled");
            });
        }

        [Test]
        public void AssistTakesTheTargetMostAttackersAreOn()
        {
            Assert.Multiple(() =>
            {
                Assert.That(BotBrain.PickRvrAssistIndex(new (int, float)[] { (1, 100), (3, 900), (2, 50) }), Is.EqualTo(1),
                    "most attackers");
                Assert.That(BotBrain.PickRvrAssistIndex(new (int, float)[] { (2, 700), (2, 300) }), Is.EqualTo(1),
                    "nearest on a tie");
                Assert.That(BotBrain.PickRvrAssistIndex(new (int, float)[0]), Is.EqualTo(-1), "nothing to assist");
            });
        }

        [Test]
        public void DoorsAndGuardsOnlyWhenNoEnemyCharacterIsNear()
        {
            Assert.Multiple(() =>
            {
                Assert.That(BotBrain.ChooseRvrAssistPool(true, true, true), Is.EqualTo(BotBrain.RvrAssistPool.EnemyCharacters),
                    "an enemy player or bot the attackers are on comes first");
                Assert.That(BotBrain.ChooseRvrAssistPool(false, true, false), Is.EqualTo(BotBrain.RvrAssistPool.Others),
                    "no enemy near: the door is fine");
                Assert.That(BotBrain.ChooseRvrAssistPool(false, true, true), Is.EqualTo(BotBrain.RvrAssistPool.None),
                    "an enemy near and the attackers on the door: no assist");
                Assert.That(BotBrain.ChooseRvrAssistPool(false, false, false), Is.EqualTo(BotBrain.RvrAssistPool.None),
                    "the attackers fight nothing");
            });
        }
    }
}
