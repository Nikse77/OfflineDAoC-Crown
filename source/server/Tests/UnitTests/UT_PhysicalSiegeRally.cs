using System;
using System.Linq;
using NUnit.Framework;

namespace DOL.GS.Tests;

[TestFixture, NonParallelizable]
public class UT_PhysicalSiegeRally
{
    [SetUp] public void ResetEvents() => RvrEventTestState.Clear();
    [TearDown] public void ClearEvents() => RvrEventTestState.Clear();
    private static (AutonomousRvrEventLayer.LiveObjective Target, AutonomousRvrEventLayer.Force[] Forces) Open(bool relic, long now, int groups = 2)
    {
        string id = Guid.NewGuid().ToString();
        var target = new AutonomousRvrEventLayer.LiveObjective(id, "Physical rally",
            relic ? AutonomousRvrEventLayer.Intent.AssaultRelicKeep : AutonomousRvrEventLayer.Intent.AssaultKeep,
            eRealm.Hibernia, 200, 300000, 400000, 100, relic, 0, 0, 10, 2);
        var forces = Enumerable.Range(0, groups).Select(i => new AutonomousRvrEventLayer.Force(
            id + ":" + i, eRealm.Albion, 8, 50, 2)).ToArray();
        // Owner 2026-11-29: relic keeps are no longer automatic targets; their event mechanics are still
        // reachable through a forced (player) siege, which is what these relic cases exercise.
        if (relic)
            Assert.That(AutonomousRvrEventLayer.ForceStart(target, eRealm.Albion, now, out string reason), Is.True, reason);
        foreach (var force in forces)
            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(force, [target], now, 0)?.TargetId, Is.EqualTo(id));
        return (target, forces);
    }
    private static void Attend(AutonomousRvrEventLayer.LiveObjective target, AutonomousRvrEventLayer.Force[] forces, int count, long now)
    {
        for (int i = 0; i < count; i++)
            AutonomousRvrEventLayer.ReportAttendance(target.Id, forces[i / 8].GroupId, eRealm.Albion, 1000 + i, true, now);
    }

    [TestCase(false)] [TestCase(true)]
    public void EveryRealmConvergesWithoutRequiringPhysicalStaging(bool relic)
    {
        long now = GameLoop.GameLoopTime;
        int attackers = relic ? 170 : 27;
        var (target, forces) = Open(relic, now, (attackers + 7) / 8);
        Attend(target, forces, attackers, now + 1);
        Assert.That(AutonomousRvrEventLayer.IsRallying(forces[0].GroupId, now + 1), Is.False);
        long ready = now + RealmEventPolicy.EarliestAssaultMilliseconds;
        Attend(target, forces, attackers, ready);
        Assert.That(AutonomousRvrEventLayer.IsBattleForce(forces[0].GroupId, ready), Is.True, "Opposing attendance cannot hold attackers at a camp.");
        AddDefenders(target, relic ? 96 : 16, ready + 1);
        Assert.That(AutonomousRvrEventLayer.IsBattleForce(forces[0].GroupId, ready + 1), Is.True);
        Assert.That(AutonomousRvrEventLayer.GetRallyOrder(forces[0].GroupId, eRealm.Albion, ready + 1), Is.Null);
        var defender = forces[0] with { GroupId = "defender", Realm = eRealm.Hibernia };
        var third = forces[0] with { GroupId = "third", Realm = eRealm.Midgard };
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(defender, [target], ready + 2, 0)?.TargetId, Is.EqualTo($"rvr-roam-{target.Id}"));
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(third, [target], ready + 2, 0)?.TargetId, Is.EqualTo($"rvr-roam-{target.Id}"));
        target = target with { UnderAttack = true };
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(defender, [target], ready + 3, 0)?.TargetId, Is.EqualTo($"rvr-roam-{target.Id}"));
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(third, [target], ready + 3, 0)?.TargetId, Is.EqualTo($"rvr-roam-{target.Id}"));
        Assert.That(AutonomousRvrEventLayer.KeepPlan(defender.GroupId, defender.Realm, ready + 3)?.Intent,
            Is.EqualTo(AutonomousRvrEventLayer.Intent.DefendEvent));
        Assert.That(AutonomousRvrEventLayer.KeepPlan(third.GroupId, third.Realm, ready + 3)?.Intent,
            Is.EqualTo(AutonomousRvrEventLayer.Intent.DefendEvent),
            "The third realm patrols the defense at 2,000 units; it never attacks the current owner");
        AutonomousRvrEventLayer.ReportAttendance(target.Id, forces[0].GroupId, eRealm.Albion, 1000, false, ready + 4);
        Assert.That(AutonomousRvrEventLayer.IsBattleForce(forces[0].GroupId, now + AutonomousRvrEventLayer.BattleLifetimeMilliseconds - 1), Is.True);
        Assert.That(AutonomousRvrEventLayer.TryConsumeRelease(forces[0].GroupId, ready + 1 + AutonomousRvrEventLayer.BattleLifetimeMilliseconds, out string reason), Is.True);
        Assert.That(reason, Does.Contain("defended"));
    }

    [Test]
    public void AnArmyDrivenOffAfterReachingTheKeepEndsTheSiegeAsDefended()
    {
        // Run 2026-10-07: Midgard was wiped at Caer Erasleigh, yet the event held Albion's defenders for four hours.
        long now = GameLoop.GameLoopTime;
        var (target, forces) = Open(false, now, 4);
        long ready = now + RealmEventPolicy.EarliestAssaultMilliseconds;
        Attend(target, forces, 27, ready);
        Assert.That(AutonomousRvrEventLayer.IsBattleForce(forces[0].GroupId, ready), Is.True);
        Assert.That(AutonomousRvrEventLayer.GetRallyOrder(forces[0].GroupId, eRealm.Albion, ready + 1), Is.Null);
        long gone = ready + AutonomousRvrEventLayer.RepelMilliseconds + 30_000;
        AutonomousRvrEventLayer.GetRallyOrder(forces[0].GroupId, eRealm.Albion, gone);
        Assert.That(AutonomousRvrEventLayer.TryConsumeRelease(forces[0].GroupId, gone, out string reason), Is.True);
        Assert.That(reason, Does.Contain("Siege defended").And.Contain("no attacker"));
    }

    [TestCase(false)] [TestCase(true)]
    public void ContinuousAssaultExpiresAfterFourHoursEvenIfNobodyArrives(bool relic)
    {
        long now = GameLoop.GameLoopTime;
        var (target, forces) = Open(relic, now);
        long duration = AutonomousRvrEventLayer.Snapshot().Single().RemainingMilliseconds;
        Assert.That(duration, Is.EqualTo(AutonomousRvrEventLayer.BattleLifetimeMilliseconds));
        long deadline = now + duration;
        Attend(target, forces, 8, deadline - 1);
        Assert.That(AutonomousRvrEventLayer.IsBattleForce(forces[0].GroupId, deadline - 1), Is.True);
        foreach (var force in forces)
        {
            Assert.That(AutonomousRvrEventLayer.TryConsumeRelease(force.GroupId, deadline, out string reason), Is.True);
            Assert.That(reason, Does.Contain("battle timer expired"));
            Assert.That(AutonomousRvrEventLayer.IsBattleForce(force.GroupId, deadline), Is.False);
        }
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(forces[1], [target], deadline + 1, 1), Is.Null);
        AutonomousRvrEventLayer.EndTarget(target.Id, deadline + 2);
        foreach (var force in forces) Assert.That(AutonomousRvrEventLayer.IsForceCommitted(force.GroupId, deadline + 3), Is.False);
    }

    [Test]
    public void MissingLocalCandidateDoesNotCancelACommittedOrOtherRealmEvent()
    {
        long now = GameLoop.GameLoopTime;
        var (target, forces) = Open(false, now);
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(forces[0], [], now + 1, 1)?.TargetId, Is.EqualTo(target.Id));
        var independent = target with { Id = target.Id + "-other", OwningRealm = eRealm.Albion };
        var otherRealm = forces[0] with { GroupId = "independent", Realm = eRealm.Midgard };
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(otherRealm, [independent], now + 2, 0), Is.Null);
        Assert.That(AutonomousRvrEventLayer.IsForceCommitted(forces[0].GroupId, now + 2), Is.True);
    }

    [Test]
    public void RelicTheftEndsTheSiegeAndOnlyTheRobbedRealmHuntsTheThief()
    {
        // Owner 2026-12-07 (C5c, b): the defenders hunt the thief; nobody escorts it and the third realm stays out.
        long now = GameLoop.GameLoopTime;
        var (target, forces) = Open(true, now, 22);
        long ready = now + RealmEventPolicy.EarliestAssaultMilliseconds;
        Attend(target, forces, 170, ready);
        AddDefenders(target, 16, ready);
        string carrier = target.Id + "-carrier";
        var anchor = target with { Id = carrier, Kind = AutonomousRvrEventLayer.Intent.HuntEnemy, OwningRealm = eRealm.Albion, IsRelicCarrier = true };
        AutonomousRvrEventLayer.StartRelicChase(target.Id, carrier, eRealm.Hibernia, anchor, ready + 60_000);
        Assert.That(AutonomousRvrEventLayer.CarrierRemainingMilliseconds(carrier, ready + 60_000), Is.EqualTo(AutonomousRvrEventLayer.RelicChaseMilliseconds));
        var defenders = Enumerable.Range(0, 2).Select(g => new AutonomousRvrEventLayer.Force(target.Id + "-def-" + g, eRealm.Hibernia, 8, 50, 2)).ToArray();
        foreach (var force in defenders)
            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(force, [], ready + 60_001, 0)?.TargetId, Is.EqualTo(carrier));
        foreach (var force in forces)
            Assert.That(AutonomousRvrEventLayer.TryConsumeRelease(force.GroupId, ready + 60_001, out _), Is.True, "The siege ended with the theft.");
        var third = new AutonomousRvrEventLayer.Force(target.Id + "-mid", eRealm.Midgard, 8, 50, 2);
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(third, [anchor], ready + 60_002, 0)?.TargetId, Is.Not.EqualTo(carrier));
        AutonomousRvrEventLayer.EndTarget(carrier, ready + 60_003);
        foreach (var force in defenders) Assert.That(AutonomousRvrEventLayer.TryConsumeRelease(force.GroupId, ready + 60_004, out _), Is.True);
    }

    [TestCase(eRealm.Albion, (ushort)200, false)]   // the thief is still in the region
    [TestCase(eRealm.Albion, (ushort)1, true)]      // through its portal, home
    [TestCase(eRealm.Hibernia, (ushort)200, true)]  // the robbed realm took it back
    public void TheHuntEndsWhenTheThiefLeavesOrTheRelicIsTakenBack(eRealm carrierRealm, ushort carrierRegion, bool ends) =>
        Assert.That(AutonomousRvrEventLayer.RelicChaseEnds(eRealm.Hibernia, 200, carrierRealm, carrierRegion), Is.EqualTo(ends));

    [Test]
    public void ADroppedRelicKeepsTheHuntGoing() =>
        Assert.That(AutonomousRvrEventLayer.RelicChaseEnds(eRealm.Hibernia, 200, null, 0), Is.False);

    [TestCase(false)] [TestCase(true)]
    public void PendingEventFillsBeforeNewOneAndLateReinforcementsRespectCaps(bool relic)
    {
        long now = GameLoop.GameLoopTime;
        int cap = relic ? AutonomousRvrEventLayer.RelicAssaultCap : AutonomousRvrEventLayer.OrdinaryAssaultCap;
        var (target, forces) = Open(relic, now, cap / 8);
        var other = target with { Id = target.Id + "-other" };
        var roam = target with { Id = target.Id + "-roam", Kind = AutonomousRvrEventLayer.Intent.Roam };
        var extra = forces[0] with { GroupId = "extra" };
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(extra, [target, other, roam], now + 1, 0)?.TargetId, Is.EqualTo(roam.Id));
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(extra with { GroupId = "reserve", RoamingReserve = true }, [target, other, roam], now + 2, 0)?.TargetId, Is.EqualTo(roam.Id));
        AutonomousRvrEventLayer.RemoveForce(forces[^1].GroupId);
        long ready = now + RealmEventPolicy.EarliestAssaultMilliseconds;
        Attend(target, forces, cap - 8, ready);
        AddDefenders(target, relic ? 96 : 16, ready);
        Assert.That(AutonomousRvrEventLayer.IsBattleForce(forces[0].GroupId, ready), Is.True);
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(extra, [target], ready + 1, 0)?.TargetId, Is.EqualTo(target.Id));
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(extra with { GroupId = "over-cap" }, [target], ready + 2, 0), Is.Null);
    }

    private static void AddDefenders(AutonomousRvrEventLayer.LiveObjective target, int count, long now)
    {
        for (int group = 0; group < (count + 7) / 8; group++)
        {
            var force = new AutonomousRvrEventLayer.Force(target.Id + "-def-" + group, target.OwningRealm, 8, 50, 2);
            var plan = AutonomousRvrEventLayer.ChooseOrJoin(force, [target], now, 0);
            Assert.That(plan, Is.Not.Null);
            Assert.That(plan?.Intent, Is.EqualTo(AutonomousRvrEventLayer.Intent.DefendEvent));
            for (int member = 0; member < 8 && group * 8 + member < count; member++)
                AutonomousRvrEventLayer.ReportAttendance(target.Id, force.GroupId, force.Realm, 2000 + group * 8 + member, true, now);
        }
    }
    private sealed class FixedRoll(double value) : Random { public override double NextDouble() => value; }
    [Test]
    public void LevelFiftyTaskSplitIsAllRvr()
    {
        // Owner 2026-11-30: the level-50 pool is the RvR pool; the v3 bot goals set 0 / 0 / 100.
        var rolls = Enumerable.Range(0, 100).Select(i => AutonomousObjectiveAssignments.RollLevelFiftyObjective(new FixedRoll(i / 100d))).ToArray();
        Assert.That(rolls.Count(k => k == eAutonomousObjectiveKind.RvR), Is.EqualTo(100));
        Assert.That(rolls.Count(k => k == eAutonomousObjectiveKind.GroupPve), Is.EqualTo(0));
        Assert.That(rolls.Count(k => k == eAutonomousObjectiveKind.SoloPve), Is.EqualTo(0));
        var record = new OfflineWorldBotRecord { Level = 50, ObjectiveRvrEligibleUtc = AutonomousObjectiveAssignments.PveCompletionRequired };
        Assert.That(AutonomousObjectiveAssignments.IsRvrEligible(record, DateTime.UtcNow), Is.False);
    }
}
