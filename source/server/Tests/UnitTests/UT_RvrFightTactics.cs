using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-17/18: the rules of the RvR fight module (RvrFightTactics).</summary>
    [TestFixture]
    public class UT_RvrFightTactics
    {
        [Test]
        public void OnlyCastersHealersAndPlayersAreProtected()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.IsProtectedVictim(true, false, false), Is.True, "a player");
                Assert.That(RvrFightTactics.IsProtectedVictim(false, true, false), Is.True, "a healer");
                Assert.That(RvrFightTactics.IsProtectedVictim(false, false, true), Is.True, "a caster");
                Assert.That(RvrFightTactics.IsProtectedVictim(false, false, false), Is.False, "another melee member is not");
            });
        }

        [Test]
        public void MeleeContactComesBeforeClosingAndRanged()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.ThreatRank(200, 250, 1800), Is.EqualTo(0), "in melee reach, however far from the tank");
                Assert.That(RvrFightTactics.ThreatRank(450, 250, 1800), Is.EqualTo(1), "closing within 500");
                Assert.That(RvrFightTactics.ThreatRank(1200, 250, 900), Is.EqualTo(2), "ranged, near the tank");
                Assert.That(RvrFightTactics.ThreatRank(1200, 250, 1100), Is.EqualTo(RvrFightTactics.NoThreat),
                    "ranged and far from the tank: not peeled");
            });
        }

        [Test]
        public void AssistTakesTheTargetMostAttackersAreOn()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.PickAssistIndex(new (int, float)[] { (1, 100), (3, 900), (2, 50) }), Is.EqualTo(1),
                    "most attackers");
                Assert.That(RvrFightTactics.PickAssistIndex(new (int, float)[] { (2, 700), (2, 300) }), Is.EqualTo(1),
                    "nearest on a tie");
                Assert.That(RvrFightTactics.PickAssistIndex(new (int, float)[0]), Is.EqualTo(-1), "nothing to assist");
            });
        }

        [Test]
        public void DoorsAndGuardsOnlyWhenNoEnemyCharacterIsNear()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.ChooseAssistPool(true, true, true), Is.EqualTo(RvrFightTactics.AssistPool.EnemyCharacters),
                    "an enemy player or bot the attackers are on comes first");
                Assert.That(RvrFightTactics.ChooseAssistPool(false, true, false), Is.EqualTo(RvrFightTactics.AssistPool.Others),
                    "no enemy near: the door is fine");
                Assert.That(RvrFightTactics.ChooseAssistPool(false, true, true), Is.EqualTo(RvrFightTactics.AssistPool.None),
                    "an enemy near and the attackers on the door: no assist");
                Assert.That(RvrFightTactics.ChooseAssistPool(false, false, false), Is.EqualTo(RvrFightTactics.AssistPool.None),
                    "the attackers fight nothing");
            });
        }
    }
}
