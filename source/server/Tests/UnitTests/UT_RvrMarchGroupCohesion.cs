using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-27: in an army march a group member follows its own leader; it never takes an army slot,
    /// even while the leader is holding or buffing.</summary>
    [TestFixture]
    public class UT_RvrMarchGroupCohesion
    {
        [TestCase(true, false, true, ExpectedResult = true, TestName = "A member with a living own leader follows it")]
        [TestCase(true, false, false, ExpectedResult = false, TestName = "The group directive belongs to another leader")]
        [TestCase(true, true, true, ExpectedResult = false, TestName = "The group leader takes the group slot")]
        [TestCase(false, false, true, ExpectedResult = false, TestName = "No living own leader: the group must recover")]
        public bool AMemberFollowsItsOwnLeaderEvenWhenTheLeaderHolds(bool living, bool isLeader, bool directiveIsOwnLeader) =>
            AutonomousWorldBotController.MemberFollowsOwnGroupLeader(living, isLeader, directiveIsOwnLeader);
    }
}
