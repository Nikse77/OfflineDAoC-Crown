using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>A far or stale member fight no longer freezes the whole group.</summary>
    [TestFixture]
    public class UT_GroupCombatReachOct5
    {
        [TestCase(true, false, 0L, 100_000L, ExpectedResult = true, TestName = "Real combat always counts")]
        [TestCase(false, false, 0L, 100_000L, ExpectedResult = false, TestName = "No fight")]
        [TestCase(false, true, 50_000L, 100_000L, ExpectedResult = true, TestName = "Fresh aggro counts")]
        [TestCase(false, true, 40_000L, 100_000L, ExpectedResult = false, TestName = "60 s of aggro without a blow stops counting")]
        public bool OnlyRealOrRecentFightsHoldTheGroup(bool realCombat, bool engaged, long since, long now) =>
            AutonomousGroupCombat.CountsAsFighting(realCombat, engaged, since, now);

        // Owner 2026-11-11: a party gathering to move on goes to a comrade still in a fight, for two minutes after its last real blow.
        [TestCase(true, false, 0L, 500_000L, ExpectedResult = true, TestName = "Real combat is always worth helping")]
        [TestCase(false, false, 0L, 100_000L, ExpectedResult = false, TestName = "No fight, nothing to help")]
        [TestCase(false, true, 0L, 100_000L, ExpectedResult = true, TestName = "A fresh engagement is helped")]
        [TestCase(false, true, 40_000L, 100_000L, ExpectedResult = true, TestName = "60 s without a blow no longer holds the group but is still helped")]
        [TestCase(false, true, 11_000L, 130_000L, ExpectedResult = true, TestName = "119 s without a blow is still helped")]
        [TestCase(false, true, 10_000L, 130_000L, ExpectedResult = false, TestName = "120 s without a blow is not helped any more")]
        public bool AMemberInAFightIsHelpedForTwoMinutesWithoutARealBlow(bool realCombat, bool engaged, long since, long now) =>
            AutonomousGroupCombat.NeedsHelp(realCombat, engaged, since, now);

        [Test]
        public void HelpOutlastsTheHoldRuleButIsBounded()
        {
            Assert.That(AutonomousGroupCombat.HelpEngagementMilliseconds, Is.EqualTo(120_000));
            Assert.That(AutonomousGroupCombat.HelpEngagementMilliseconds, Is.GreaterThan(AutonomousGroupCombat.StaleEngagementMilliseconds));
        }

        [Test]
        public void HelpReachesBeyondAssistRange()
        {
            Assert.That(AutonomousGroupCombat.HelpRadius, Is.GreaterThan(DOL.AI.Brain.BotBrain.GROUP_DEFENSE_ASSIST_RADIUS));
        }
    }
}
