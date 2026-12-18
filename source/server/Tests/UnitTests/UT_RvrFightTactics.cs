using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-17/18: the rules of the RvR fight module (RvrFightTactics).</summary>
    [TestFixture]
    public class UT_RvrFightTactics
    {
        [Test]
        public void AutonomousBotsAndCompanionsFightByTheRvrRules()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.FightsByRvrRules(true, false, true), Is.True, "an autonomous bot in RvR");
                Assert.That(RvrFightTactics.FightsByRvrRules(true, true, true), Is.True, "an autonomous bot in a player's group");
                Assert.That(RvrFightTactics.FightsByRvrRules(false, true, true), Is.True, "a temporary helper in a player's group");
                Assert.That(RvrFightTactics.FightsByRvrRules(false, false, true), Is.False, "a bot with neither");
                Assert.That(RvrFightTactics.FightsByRvrRules(true, true, false), Is.False, "outside RvR");
            });
        }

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

        [Test]
        public void ShamansAndBardsAlsoKeepAwayFromMeleeInRvr()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.KeepsDistance(true, eCharacterClass.Cleric), Is.True, "the epic boss classes");
                Assert.That(RvrFightTactics.KeepsDistance(false, eCharacterClass.Shaman), Is.True, "a Shaman");
                Assert.That(RvrFightTactics.KeepsDistance(false, eCharacterClass.Bard), Is.True, "a Bard, grouped or not");
                Assert.That(RvrFightTactics.KeepsDistance(false, eCharacterClass.Friar), Is.False, "a Friar keeps its rules");
                Assert.That(RvrFightTactics.KeepsDistance(false, eCharacterClass.Warden), Is.False, "a Warden keeps its rules");
            });
        }

        [Test]
        public void OnlyAnEnemyFightingInMeleeStartsAnEscape()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.FightsInMelee(true, false, false), Is.True, "attacking with a melee weapon");
                Assert.That(RvrFightTactics.FightsInMelee(false, false, false), Is.False, "attack off: a caster standing near");
                Assert.That(RvrFightTactics.FightsInMelee(true, true, false), Is.False, "casting");
                Assert.That(RvrFightTactics.FightsInMelee(true, false, true), Is.False, "an archer");
            });
        }

        [Test]
        public void QuickcastOnlyForAControlSpellAnInterruptionWouldStop()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.UsesQuickCastForControl(true, true, false, true, true), Is.True, "interrupted, ready, power");
                Assert.That(RvrFightTactics.UsesQuickCastForControl(false, true, false, true, true), Is.False, "instant: no need");
                Assert.That(RvrFightTactics.UsesQuickCastForControl(true, false, false, true, true), Is.False, "not interrupted");
                Assert.That(RvrFightTactics.UsesQuickCastForControl(true, true, true, true, true), Is.False, "uninterruptible anyway");
                Assert.That(RvrFightTactics.UsesQuickCastForControl(true, true, false, false, true), Is.False, "Quickcast waiting or missing");
                Assert.That(RvrFightTactics.UsesQuickCastForControl(true, true, false, true, false), Is.False, "not the power for twice");
            });
        }

        [Test]
        public void AnEnemyWithinItsMeleeReachPlusTheMarginIsOnTheBot()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.IsMeleeContact(350, 200), Is.True, "reach 200 + margin 150");
                Assert.That(RvrFightTactics.IsMeleeContact(351, 200), Is.False, "just beyond");
            });
        }

        [Test]
        public void AHealerHealsBeforeOrDuringAnEscapeOnlyForAnEmergency()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.HealsDuringEscape(39), Is.True, "below 40%");
                Assert.That(RvrFightTactics.HealsDuringEscape(40), Is.False, "40% and above: escape first");
            });
        }

        [Test]
        public void TheThirdEscapeInTheWindowStartsAHold()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RvrFightTactics.StartsEscapeHold(2), Is.False, "two escapes so far: one more");
                Assert.That(RvrFightTactics.StartsEscapeHold(3), Is.True, "three escapes so far: fight back instead");
            });
        }

        [Test]
        public void TheEscapeGoesBehindTheTankAwayFromTheEnemy()
        {
            Vector2 behind = RvrFightTactics.BehindTankPoint(new Vector2(1000, 1000), new Vector2(1000, 700));
            Vector2 away = RvrFightTactics.AwayPoint(new Vector2(0, 0), new Vector2(-100, 0));
            Assert.Multiple(() =>
            {
                Assert.That(behind.X, Is.EqualTo(1000).Within(0.01), "on the line from the enemy through the tank");
                Assert.That(behind.Y, Is.EqualTo(1000 + RvrFightMode.BehindTankDistance).Within(0.01), "150 beyond the tank");
                Assert.That(away.X, Is.EqualTo(RvrFightMode.EscapeAwayDistance).Within(0.01), "500 straight away from the enemy");
                Assert.That(away.Y, Is.EqualTo(0).Within(0.01));
                Assert.That(RvrFightTactics.AwayPoint(new Vector2(5, 5), new Vector2(5, 5)).X, Is.EqualTo(5 + RvrFightMode.EscapeAwayDistance).Within(0.01),
                    "enemy on the same spot: a fixed direction, never NaN");
            });
        }
    }
}
