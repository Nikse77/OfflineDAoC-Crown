using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-25: a bot sees a hidden enemy by the rule a player has (GamePlayer.CanDetect): the level of the one looking minus the
    /// stealth specialization of the hidden one, times 20 plus 325, and Detect Hidden against an enemy without it: 50 per level and 650.
    /// Owner 2026-12-15: the bases were raised from 125 and 250 to 325 and 650 (level 50 with composite 50 Stealth: 325 normally, 650 with
    /// Detect Hidden). The full range applies inside the 120 degree arc ahead, half of it in the rest of the circle, and nobody sees a hidden
    /// enemy in the 25 degree blind arc behind.
    /// </summary>
    [TestFixture]
    public class UT_HiddenSight
    {
        [TestCase(50, 40, false, false, false, false, 0, 525)]   // (50-40)*20+325
        [TestCase(50, 35, false, false, false, false, 0, 625)]
        [TestCase(50, 40, true, false, false, false, 0, 1_150)] // Detect Hidden: (50-40)*50+650
        [TestCase(50, 40, true, true, false, false, 0, 525)]    // both have it: no bonus
        [TestCase(50, 40, true, false, true, false, 0, 525)]    // camouflaged: no bonus
        [TestCase(50, 40, false, false, false, false, 100, 625)]
        [TestCase(50, 40, false, false, false, true, 0, 0)]     // vanished: nobody sees it
        [TestCase(50, 50, false, false, false, false, 0, 325)]   // composite 50: normal base
        [TestCase(50, 50, true, false, false, false, 0, 650)]    // composite 50: Detect Hidden base
        [TestCase(50, 50, true, true, false, false, 0, 325)]     // composite 50: both have it
        [TestCase(50, 48, false, false, false, false, 0, 365)]   // composite 48: (50-48)*20+325
        [TestCase(50, 0, false, false, false, false, 0, 1_325)]
        [TestCase(50, 0, true, false, false, false, 0, 1_900)]  // capped at 1,900
        public void TheRangeIsThePlayersFormula(int viewerLevel, int stealthSpec, bool viewerDetectHidden, bool targetDetectHidden,
            bool camouflaged, bool vanished, int buffBonus, int expected) =>
            Assert.That(BotRvrAmbush.HiddenSightRange(viewerLevel, stealthSpec, viewerDetectHidden, targetDetectHidden, camouflaged, vanished,
                buffBonus), Is.EqualTo(expected));

        [Test]
        public void SeeHiddenMatchesThePlayerFormula()
        {
            Assert.Multiple(() =>
            {
                Assert.That(BotRvrAmbush.HiddenSightRange(50, 30, false, false, false, false, 0, true, false), Is.EqualTo(1_620));
                Assert.That(BotRvrAmbush.HiddenSightRange(50, 30, false, false, false, false, 0, true, true), Is.EqualTo(725));
                Assert.That(BotRvrAmbush.HiddenSightRange(50, 30, false, false, true, false, 0, true, false), Is.EqualTo(725));
                Assert.That(BotRvrAmbush.HiddenSightRange(50, 30, false, false, false, false, 100, true, false), Is.EqualTo(1_720));
                Assert.That(BotRvrAmbush.HiddenSightRange(50, 50, false, false, false, false, 0, true, false), Is.EqualTo(900));
                Assert.That(BotRvrAmbush.HiddenSightRange(50, 0, false, false, false, false, 0, true, false), Is.EqualTo(1_900));
            });
        }

        [Test]
        public void UnknownSpecsAreNotNegative()
        {
            Assert.That(BotRvrAmbush.HiddenSightRange(50, -5, false, false, false, false), Is.EqualTo(1_325));
            Assert.That(BotRvrAmbush.HiddenSightRange(50, 80, false, false, false, false), Is.EqualTo(325), "a spec above 50 counts as 50");
        }

        [TestCase(0, true)] [TestCase(59, true)] [TestCase(60, false)] [TestCase(61, false)] [TestCase(180, false)] [TestCase(300, true)]
        public void TheArcAheadIsOneHundredAndTwentyDegrees(float angle, bool inside) =>
            Assert.That(BotRvrAmbush.InHiddenSightArc(angle), Is.EqualTo(inside));

        [TestCase(180, true)] [TestCase(167.5f, true)] [TestCase(192.5f, true)] [TestCase(167, false)] [TestCase(193, false)]
        [TestCase(0, false)] [TestCase(160, false)]
        public void TheBlindArcIsTwentyFiveDegreesCentredBehind(float angle, bool blind) =>
            Assert.That(BotRvrAmbush.InHiddenBlindArc(angle), Is.EqualTo(blind));

        [Test]
        public void AHiddenEnemyIsSeenAtFullRangeAheadAndAtHalfRangeBeside()
        {
            // range 325: full ahead, half (162) in the rest of the circle outside the blind arc
            Assert.That(BotRvrAmbush.SeesHidden(true, 325, 300, 0), Is.True);
            Assert.That(BotRvrAmbush.SeesHidden(true, 325, 300, 160), Is.False);
            Assert.That(BotRvrAmbush.SeesHidden(true, 325, 160, 160), Is.True);
            Assert.That(BotRvrAmbush.SeesHidden(true, 325, 400, 0), Is.False);
        }

        [Test]
        public void NobodySeesAHiddenEnemyInTheBlindArcBehind()
        {
            Assert.That(BotRvrAmbush.SeesHidden(true, 325, 10, 180), Is.False, "blind, even at ten units");
            Assert.That(BotRvrAmbush.SeesHidden(true, 325, 10, 170), Is.False);
            Assert.That(BotRvrAmbush.SeesHidden(true, 325, 300, 0), Is.True, "full range ahead is unchanged");
            Assert.That(BotRvrAmbush.SeesHidden(true, 325, 160, 160), Is.True, "outside the blind arc, half the range is unchanged");
            Assert.That(BotRvrAmbush.SeesHidden(true, 325, 300, 160), Is.False);
        }

        [Test]
        public void AVisibleEnemyIsNotThisRulesBusiness() =>
            Assert.That(BotRvrAmbush.SeesHidden(false, 0, 5_000, 180), Is.True);
    }
}
