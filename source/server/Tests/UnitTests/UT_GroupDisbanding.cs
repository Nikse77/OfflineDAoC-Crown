using System.Linq;
using NUnit.Framework;

namespace DOL.GS.Tests;

[TestFixture]
public sealed class UT_GroupDisbanding
{
    private static AutonomousBotGroupCoordinator.DisbandMember Here(float distance = 100) => new(true, false, true, distance);

    // Owner 2026-11-14: when the time of an RvR group is up its destination is the nearest border keep, and it dissolves there.
    [Test]
    public void TheGroupDissolvesOnlyWhenTheLeaderIsAtTheKeepAndEveryLivingMemberIsWithIt()
    {
        var gathered = Enumerable.Repeat(Here(), 7).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBotGroupCoordinator.DisbandComplete(true, gathered), Is.True, "everybody at the keep");
            Assert.That(AutonomousBotGroupCoordinator.DisbandComplete(false, gathered), Is.False, "the leader has not arrived");
            Assert.That(AutonomousBotGroupCoordinator.DisbandComplete(true, gathered.Append(Here(AutonomousBotGroupCoordinator.DisbandGatherRadius + 1))),
                Is.False, "a member still on the way");
            Assert.That(AutonomousBotGroupCoordinator.DisbandComplete(true, gathered.Append(Here(AutonomousBotGroupCoordinator.DisbandGatherRadius))),
                Is.True, "a member at the edge of the radius");
            Assert.That(AutonomousBotGroupCoordinator.DisbandComplete(true, gathered.Append(new(true, false, false, 0))),
                Is.False, "a member in another region has not followed the leader");
        });
    }

    [Test]
    public void AMemberWaitingAtTheKeepAfterAReleaseIsThereAndTheDeadDoNotHoldTheGroup()
    {
        var gathered = Enumerable.Repeat(Here(), 5).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBotGroupCoordinator.DisbandComplete(true, gathered.Append(new(true, true, false, 0))), Is.True,
                "released and waiting at the keep, in whatever region it is");
            Assert.That(AutonomousBotGroupCoordinator.DisbandComplete(true, gathered.Append(new(false, false, false, 0))), Is.True,
                "a corpse does not hold the group");
            Assert.That(AutonomousBotGroupCoordinator.DisbandComplete(true, []), Is.True, "a leader alone at the keep");
        });
    }
}
