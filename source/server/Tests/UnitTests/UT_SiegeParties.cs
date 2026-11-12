using System;
using System.Linq;
using NUnit.Framework;

namespace DOL.GS.Tests;

/// <summary>Siege recruits who answered alone are merged into one party that keeps their reservation (owner 2026-10-07).</summary>
[TestFixture, NonParallelizable]
public class UT_SiegeParties
{
    [SetUp] public void ResetEvents() => RvrEventTestState.Clear();
    [TearDown] public void ClearEvents() => RvrEventTestState.Clear();

    [Test]
    public void ABotOnItsOwnNeverJoinsAnAssaultOrADefenseOnlyAGroupFormedBeforeDoes()
    {
        // Owner 2026-11-12: solo recruits used to merge into committed parties of three or more while the army marched; a bot on its own
        // now takes no part in an assault, so there is nobody to merge.
        long now = GameLoop.GameLoopTime;
        string id = Guid.NewGuid().ToString();
        var target = new AutonomousRvrEventLayer.LiveObjective(id, "Party rally", AutonomousRvrEventLayer.Intent.AssaultKeep,
            eRealm.Hibernia, 200, 300000, 400000, 100, false, 0, 0, 10, 2);
        var opener = new AutonomousRvrEventLayer.Force(id + ":warband", eRealm.Albion, 8, 50, 2);
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(opener, [target], now, 0)?.TargetId, Is.EqualTo(id));
        foreach (long member in new long[] { 501, 502, 503 })
            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(new AutonomousRvrEventLayer.Force($"rvr-{member}", eRealm.Albion, 1, 50, 0,
                MemberIds: [member]), [target], now, 0)?.TargetId, Is.Not.EqualTo(id));
        var smallGroup = new AutonomousRvrEventLayer.Force("small-group", eRealm.Albion, 3, 50, 0);
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(smallGroup, [target], now, 0)?.TargetId, Is.Not.EqualTo(id));
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(new AutonomousRvrEventLayer.Force("rvr-504", eRealm.Hibernia, 1, 50, 0, MemberIds: [504]), [target], now, 0)?.TargetId,
            Is.Not.EqualTo(id), "nor a defense");
        Assert.That(AutonomousRvrEventLayer.SoloSiegeRosters(now).Any(r => r.EventId == id), Is.False);
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousRvrEventLayer.MayJoinEventAsForce(1), Is.False);
            Assert.That(AutonomousRvrEventLayer.MayJoinEventAsForce(AutonomousRvrCoalition.MinimumGroupMembers), Is.True);
        });
    }
}
