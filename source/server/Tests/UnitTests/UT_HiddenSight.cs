using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-25: a bot sees a hidden enemy by the rule a player has (GamePlayer.CanDetect): the level of the one looking minus the
    /// stealth specialization of the hidden one, times 20 plus 125, and Detect Hidden against an enemy without it: 50 per level and 250. The
    /// full range applies inside the 120 degree arc ahead, half of it in the rest of the circle.
    /// </summary>
    [TestFixture]
    public class UT_HiddenSight
    {
        [TestCase(50, 40, false, false, false, false, 0, 325)]   // (50-40)*20+125
        [TestCase(50, 35, false, false, false, false, 0, 425)]
        [TestCase(50, 40, true, false, false, false, 0, 750)]   // Detect Hidden: (50-40)*50+250
        [TestCase(50, 40, true, true, false, false, 0, 325)]    // both have it: no bonus
        [TestCase(50, 40, true, false, true, false, 0, 325)]    // camouflaged: no bonus
        [TestCase(50, 40, false, false, false, false, 100, 425)]
        [TestCase(50, 40, false, false, false, true, 0, 0)]     // vanished: nobody sees it
        [TestCase(50, 0, false, false, false, false, 0, 1_125)]
        [TestCase(50, 0, true, false, false, false, 0, 1_900)]  // capped at 1,900
        public void TheRangeIsThePlayersFormula(int viewerLevel, int stealthSpec, bool viewerDetectHidden, bool targetDetectHidden,
            bool camouflaged, bool vanished, int buffBonus, int expected) =>
            Assert.That(BotRvrAmbush.HiddenSightRange(viewerLevel, stealthSpec, viewerDetectHidden, targetDetectHidden, camouflaged, vanished,
                buffBonus), Is.EqualTo(expected));

        [Test]
        public void UnknownSpecsAreNotNegative()
        {
            Assert.That(BotRvrAmbush.HiddenSightRange(50, -5, false, false, false, false), Is.EqualTo(1_125));
            Assert.That(BotRvrAmbush.HiddenSightRange(50, 80, false, false, false, false), Is.EqualTo(125), "a spec above 50 counts as 50");
        }

        [TestCase(0, true)] [TestCase(59, true)] [TestCase(60, true)] [TestCase(61, false)] [TestCase(180, false)] [TestCase(300, true)]
        public void TheArcAheadIsOneHundredAndTwentyDegrees(float angle, bool inside) =>
            Assert.That(BotRvrAmbush.InHiddenSightArc(angle), Is.EqualTo(inside));

        [Test]
        public void AHiddenEnemyIsSeenAtFullRangeAheadAndAtHalfRangeBehind()
        {
            var viewer = (RealmBot)RuntimeHelpers.GetUninitializedObject(typeof(RealmBot));
            var hidden = (RealmBot)RuntimeHelpers.GetUninitializedObject(typeof(RealmBot));
            viewer.Level = 50;
            hidden.Level = 40; // an unobserved bot's modified spec level is its level
            hidden.Flags |= GameNPC.eFlags.STEALTH;

            Assert.That(BotRvrAmbush.SeesHidden(viewer, hidden, 300, 0), Is.True);
            Assert.That(BotRvrAmbush.SeesHidden(viewer, hidden, 300, 180), Is.False, "half of 325 is 162 behind");
            Assert.That(BotRvrAmbush.SeesHidden(viewer, hidden, 160, 180), Is.True);
            Assert.That(BotRvrAmbush.SeesHidden(viewer, hidden, 400, 0), Is.False);
        }

        [Test]
        public void AVisibleEnemyIsNotThisRulesBusiness()
        {
            var viewer = (RealmBot)RuntimeHelpers.GetUninitializedObject(typeof(RealmBot));
            var visible = (RealmBot)RuntimeHelpers.GetUninitializedObject(typeof(RealmBot));
            viewer.Level = 50;
            visible.Level = 50;

            Assert.That(visible.IsStealthed, Is.False);
            Assert.That(BotRvrAmbush.SeesHidden(viewer, visible, 5_000, 180), Is.True);
        }

        private class RealmBot : GameBot
        {
            protected RealmBot() : base((DOL.Database.OfflineWorldBotRecord)null) { }
        }
    }
}
