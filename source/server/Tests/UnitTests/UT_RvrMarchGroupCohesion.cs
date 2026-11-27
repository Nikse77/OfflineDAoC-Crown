using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-27: a march group member follows its own leader; a leaderless member (successor
    /// election pending) or a member whose directive is not aligned yet waits with the party instead of taking
    /// an army slot.</summary>
    [TestFixture]
    public class UT_RvrMarchGroupCohesion
    {
        [TestCase(false, false, false, false, ExpectedResult = AutonomousWorldBotController.OwnGroupLeaderDecision.NotAGroupMember)]
        [TestCase(true, true, true, true, ExpectedResult = AutonomousWorldBotController.OwnGroupLeaderDecision.NotAGroupMember)]
        [TestCase(true, false, false, true, ExpectedResult = AutonomousWorldBotController.OwnGroupLeaderDecision.WaitForSuccessor)]
        [TestCase(true, false, true, true, ExpectedResult = AutonomousWorldBotController.OwnGroupLeaderDecision.Follow)]
        [TestCase(true, false, true, false, ExpectedResult = AutonomousWorldBotController.OwnGroupLeaderDecision.WaitForDirective)]
        public AutonomousWorldBotController.OwnGroupLeaderDecision TheMarchDecidesWhoFollows(bool hasGroup, bool botIsLeader,
            bool hasLivingLeader, bool directiveIsOwn) =>
            AutonomousWorldBotController.DecideOwnGroupLeader(hasGroup, botIsLeader, hasLivingLeader, directiveIsOwn);
    }
}
