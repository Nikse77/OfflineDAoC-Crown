using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-02: a player may duel their own companion only while the group
    /// holds exactly the two of them; every other group keeps the old refusal.</summary>
    [TestFixture]
    public class UT_BotDuelEligibility
    {
        [TestCase(false, true, true, 2, true)]
        [TestCase(true, true, true, 2, false)]   // autonomous bot
        [TestCase(false, false, true, 2, false)]  // not the challenger's companion
        [TestCase(false, true, false, 2, false)]  // different groups
        [TestCase(false, true, true, 1, false)]
        [TestCase(false, true, true, 3, false)]
        public void CompanionDuoNeedsExactlyTheOwnerAndTheCompanion(bool autonomous,
            bool ownedByChallenger, bool sameGroup, int groupMembers, bool expected) =>
            Assert.That(BotDuelEligibility.IsCompanionDuo(autonomous, ownedByChallenger,
                sameGroup, groupMembers), Is.EqualTo(expected));
    }
}
