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

    // Owner 2026-11-22: a group whose time is up leaves for the border keep even while an open regroup vetoes every
    // pull; the hold before a new pull used to keep its leader standing forever.
    [Test]
    public void TheLeaderOfADisbandingGroupLeavesEvenWhileRegrouping()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBotGroupCoordinator.DisbandLeaderMustLeave(true, true), Is.True, "the leader goes to the keep");
            Assert.That(AutonomousBotGroupCoordinator.DisbandLeaderMustLeave(true, false), Is.False, "a member follows its leader");
            Assert.That(AutonomousBotGroupCoordinator.DisbandLeaderMustLeave(false, true), Is.False, "the ordinary hold is unchanged");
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

    // Owner 2026-11-17: the only border keep of a realm is the one with the frontier porter (the second classic keep is not offered).
    [Test]
    public void EachRealmHasOnlyTheBorderKeepWithThePorter()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousRvrStaging.BorderKeeps(eRealm.Albion).Select(keep => keep.Name), Is.EqualTo(new[] { "Castle Sauvage" }));
            Assert.That(AutonomousRvrStaging.BorderKeeps(eRealm.Midgard).Select(keep => keep.Name), Is.EqualTo(new[] { "Svasud Faste" }));
            Assert.That(AutonomousRvrStaging.BorderKeeps(eRealm.Hibernia).Select(keep => keep.Name), Is.EqualTo(new[] { "Druim Ligen" }));
            var midgard = AutonomousRvrStaging.BorderKeeps(eRealm.Midgard);
            Assert.That(AutonomousRvrStaging.TryNearestInRegion(midgard, 100, new(704000, 738000), out var near), Is.True);
            Assert.That(near.Name, Is.EqualTo("Svasud Faste"), "even standing at Vindsaul Faste");
            Assert.That(AutonomousRvrStaging.TryNearestInRegion(midgard, 1, new(654000, 294000), out _), Is.False,
                "no border keep of Midgard in Hadrian's Wall: the portal keep there is used (TryGetBorderKeepHere)");
        });
    }
}
