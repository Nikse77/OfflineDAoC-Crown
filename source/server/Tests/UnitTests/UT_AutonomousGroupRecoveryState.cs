using System;
using NUnit.Framework;
using Member = DOL.GS.AutonomousGroupRecoveryState.Member;

namespace DOL.GS.Tests;

[TestFixture]
public sealed class UT_AutonomousGroupRecoveryState
{
    private static Member[] Ready() => [new(1, 0, true), new(2, 0, true), new(3, 0, true)];

    [Test]
    public void AMemberWaitingAtItsKeepDoesNotReopenTheRegroupThatCompletedWithoutIt()
    {
        var recovery = new AutonomousGroupRecoveryState();
        Member[] members = [new(1, 0, true), new(2, 0, true), new(3, 0, true)];
        recovery.Observe(members, true);
        members[2] = members[2] with { Deaths = 1, Returning = true };       // died, released, waits at its keep
        Assert.That(recovery.Observe(members, true), Is.True, "the death opens one regroup");
        Member[] present = [members[0], members[1]];
        Assert.That(recovery.TryComplete(present, 0), Is.False);
        Assert.That(recovery.TryComplete(present, AutonomousGroupRecoveryState.ReadySettleMilliseconds), Is.True);
        recovery.AcceptWaiting(members);

        Assert.That(recovery.Observe(members, true), Is.False, "the comrade still waits: no second regroup");
        Assert.That(recovery.IsRegrouping, Is.False);

        members[2] = members[2] with { Returning = false };                    // the leader fetched it
        Assert.That(recovery.Observe(members, true), Is.False);
        members[2] = members[2] with { Deaths = 2, Returning = true };         // it dies again: a real casualty
        Assert.That(recovery.Observe(members, true), Is.True);
    }

    [Test]
    public void AFinishedEventStartsAReturnEvenWhenNobodyDied()
    {
        var recovery = new AutonomousGroupRecoveryState();
        Member[] members = Ready();

        Assert.That(recovery.Observe(members, true), Is.False, "no casualty");
        recovery.BeginReturn();
        Assert.That(recovery.IsRegrouping, Is.True);
        Assert.That(recovery.TryComplete(members, 0), Is.False);
        Assert.That(recovery.TryComplete(members, AutonomousGroupRecoveryState.ReadySettleMilliseconds), Is.True);
    }

    [Test]
    public void AnEventReturnWaitsForEveryMemberAtTheBorderKeep()
    {
        var recovery = new AutonomousGroupRecoveryState();
        Member[] members = [new(1, 0, true), new(2, 0, true, Returning: true), new(3, 0, true)];

        recovery.BeginReturn();
        Assert.That(recovery.TryComplete(members, 0, members.Length, acceptReturningAtRendezvous: true), Is.False);
        Assert.That(recovery.TryComplete(members, AutonomousGroupRecoveryState.ReadySettleMilliseconds,
            members.Length, acceptReturningAtRendezvous: true), Is.True);
        Assert.That(recovery.TryComplete(members, AutonomousGroupRecoveryState.ReadySettleMilliseconds), Is.False,
            "the return already completed");
    }

    [Test]
    public void AnEventReturnDoesNotAcceptAReplacementOrAbsentMember()
    {
        var recovery = new AutonomousGroupRecoveryState();
        Member[] present = [new(1, 0, true), new(2, 0, true)];

        recovery.BeginReturn();
        Assert.That(recovery.TryComplete(present, 0, 3, acceptReturningAtRendezvous: true), Is.False,
            "one member is missing");
    }

    [Test]
    public void AGroupIsWipedWhenEveryMemberIsDeadOrWaitingAtItsKeep()
    {
        Assert.That(AutonomousGroupRecoveryState.IsWiped([new(1, 1, false), new(2, 1, true, Returning: true), new(3, 1, false)]), Is.True);
        Assert.That(AutonomousGroupRecoveryState.IsWiped([new(1, 1, false), new(2, 0, true)]), Is.False, "one member is still on its feet");
        Assert.That(AutonomousGroupRecoveryState.IsWiped([]), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PartialAndFullWipesStartOneRecoveryEpisode(bool fullWipe)
    {
        var recovery = new AutonomousGroupRecoveryState();
        Member[] members = Ready();
        recovery.Observe(members, false);
        members[0] = members[0] with { Alive = false, Deaths = 1 };
        if (fullWipe)
            for (int i = 1; i < members.Length; i++) members[i] = members[i] with { Alive = false, Deaths = 1 };
        Assert.That(recovery.HasCasualty(members), Is.True);
        Assert.That(recovery.Observe(members, true), Is.True);
        Assert.That(recovery.Observe(members, true), Is.False, "No repeated penalty/log for the same recovery episode");
        Assert.That(recovery.TryComplete(members, 9_000_000), Is.False);
        Assert.That(recovery.IsRegrouping, Is.True, "A wipe does not vote to disband");
    }

    [Test]
    public void DeathFollowedByResurrectionBetweenPulsesStillTriggersRecovery()
    {
        var recovery = new AutonomousGroupRecoveryState();
        Member[] members = Ready();
        recovery.Observe(members, false);
        members[1] = members[1] with { Deaths = 1 };
        Assert.That(recovery.HasCasualty(members), Is.True);
        Assert.That(recovery.Observe(members, true), Is.True);
    }

    [Test]
    public void InitialAssemblyDoesNotStartARecoveryTaskOrClock()
    {
        var recovery = new AutonomousGroupRecoveryState();
        Member[] members = Ready();
        members[1] = members[1] with { Alive = false };
        Assert.That(recovery.Observe(members, false), Is.False);
        Assert.That(recovery.IsRegrouping, Is.False);
    }

    [TestCase("dead")]
    [TestCase("returning")]
    [TestCase("riding")]
    [TestCase("distant")]
    [TestCase("combat")]
    [TestCase("resources")]
    public void EveryMemberMustBeRecoveredBeforeDeparture(string obstacle)
    {
        var recovery = new AutonomousGroupRecoveryState();
        Member[] members = Ready();
        members[0] = members[0] with { Alive = false };
        recovery.Observe(members, true);
        members = Ready();
        members[1] = obstacle switch
        {
            "dead" => members[1] with { Alive = false },
            "returning" => members[1] with { Returning = true },
            "riding" => members[1] with { Riding = true },
            "distant" => members[1] with { AtRendezvous = false },
            "combat" => members[1] with { Busy = true },
            _ => members[1] with { ResourcesReady = false },
        };
        Assert.That(recovery.TryComplete(members, 0), Is.False);
        Assert.That(recovery.TryComplete(members, 60_000), Is.False);
        members = Ready();
        Assert.That(recovery.TryComplete(members, 61_000), Is.False);
        Assert.That(recovery.TryComplete(members, 65_999), Is.False);
        Assert.That(recovery.TryComplete(members, 66_000), Is.True);
        Assert.That(recovery.IsRegrouping, Is.False);
    }

    [Test]
    public void NewCombatResetsSettlingAndLaterCasualtyStartsANewEpisode()
    {
        var recovery = new AutonomousGroupRecoveryState();
        Member[] members = Ready();
        members[0] = members[0] with { Alive = false, Deaths = 1 };
        recovery.Observe(members, true);
        members[0] = members[0] with { Alive = true };
        recovery.TryComplete(members, 0);
        members[2] = members[2] with { Busy = true };
        Assert.That(recovery.TryComplete(members, 4_000), Is.False);
        members[2] = members[2] with { Busy = false };
        Assert.That(recovery.TryComplete(members, 6_000), Is.False);
        Assert.That(recovery.TryComplete(members, 11_000), Is.True);
        Assert.That(recovery.Observe(members, true), Is.False);
        members[0] = members[0] with { Deaths = 2 };
        Assert.That(recovery.Observe(members, true), Is.True);
    }

    [TestCase(eAutonomousObjectiveKind.GroupPve)]
    [TestCase(eAutonomousObjectiveKind.RvR)]
    public void SharedTaskStillExpiresWhileTheWholeGroupIsRecovering(eAutonomousObjectiveKind kind)
    {
        var recovery = new AutonomousGroupRecoveryState();
        var clock = new AutonomousGroupTaskClock(kind, new Random(7));
        clock.Start(100, DateTime.UtcNow);
        long deadline = clock.DeadlineTick.Value;
        Member[] members = [new(1, 1, false), new(2, 1, false)];
        recovery.Observe(members, clock.HasStarted);
        Assert.That(recovery.TryComplete(members, deadline), Is.False);
        Assert.That(clock.Start(deadline, DateTime.UtcNow), Is.False);
        Assert.That(clock.DeadlineTick, Is.EqualTo(deadline));
        Assert.That(clock.HasExpired(deadline), Is.True);
        Assert.That(clock.RemainingMilliseconds(deadline), Is.Zero);
    }

    [Test]
    public void AnotherDeathDuringRecoveryRestartsSettlingEvenIfAlreadyResurrected()
    {
        var recovery = new AutonomousGroupRecoveryState();
        Member[] members = Ready();
        members[0] = members[0] with { Alive = false, Deaths = 1 };
        recovery.Observe(members, true);
        members[0] = members[0] with { Alive = true };
        recovery.TryComplete(members, 0);
        members[1] = members[1] with { Deaths = 1 };
        Assert.That(recovery.Observe(members, true), Is.False);
        Assert.That(recovery.TryComplete(members, 6_000), Is.False);
        Assert.That(recovery.TryComplete(members, 11_000), Is.True);
    }

    [Test]
    public void DisconnectedMemberLeavingDoesNotRestartTheRemainingGroupsTask()
    {
        var recovery = new AutonomousGroupRecoveryState();
        var clock = new AutonomousGroupTaskClock(eAutonomousObjectiveKind.GroupPve, new Random(7));
        clock.Start(100, DateTime.UtcNow);
        long deadline = clock.DeadlineTick.Value;
        Member[] original = Ready();
        recovery.Observe(original, true);
        original[2] = original[2] with { Deaths = 1, Returning = true,
            AtRendezvous = false };
        Assert.That(recovery.Observe(original, true), Is.True);
        Assert.That(recovery.TryComplete(original, 1_000), Is.False);

        // Coordinator may remove an unreachable member only after its bounded
        // route retry and viable-composition check. Recovery then settles the
        // remaining roster without reviving the old clock or stale member.
        Member[] remaining = [original[0], original[1]];
        Assert.That(recovery.TryComplete(remaining, 1_000), Is.False);
        Assert.That(recovery.TryComplete(remaining, 6_000), Is.True);
        Assert.That(clock.DeadlineTick, Is.EqualTo(deadline));
        Assert.That(clock.Start(6_000, DateTime.UtcNow), Is.False);
    }

    // Run of 2026-11-03: midgard-b041b5-029 stayed in a regroup for forty minutes. Two released members waited at their
    // frontier keep (Returning) while the six others stood ready around the leader. The coordinator hands TryComplete
    // only the members that are present, but it calls Observe with the whole roster on every pulse, and Observe clears
    // the five second settle clock whenever any member is Returning.
    [Test]
    public void MembersWaitingAtTheKeepDoNotKeepAReadyPartyFromSettling()
    {
        var recovery = new AutonomousGroupRecoveryState();
        Member[] roster = Ready();
        recovery.Observe(roster, true);
        roster[2] = roster[2] with { Alive = false, Deaths = 1 };
        Assert.That(recovery.Observe(roster, true), Is.True);
        roster[2] = roster[2] with { Alive = true, Returning = true, AtRendezvous = false };

        bool completed = false;
        for (long now = 0; now <= 60_000 && !completed; now += 500)
        {
            recovery.Observe(roster, true);
            Member[] present = Array.FindAll(roster, member => member.Alive && !member.Returning);
            if (now % 1_000 == 0)
                completed = recovery.TryComplete(present, now);
        }

        Assert.That(completed, Is.True, "The ready members settle in five seconds; the one waiting at its keep is fetched later");
    }

    [TestCase(90, 80, 80, true, true)]
    [TestCase(89, 100, 100, true, false)]
    [TestCase(100, 79, 100, true, false)]
    [TestCase(100, 100, 79, true, false)]
    [TestCase(90, 0, 80, false, true)]
    public void RecoveryUsesRealClassResources(int health, int power, int endurance, bool caster, bool ready) =>
        Assert.That(AutonomousGroupRecoveryState.ResourcesReady(health, power, endurance, caster), Is.EqualTo(ready));

    private sealed class FixedRoll(double roll) : Random
    {
        public override double NextDouble() => roll;
    }

    [TestCase(0, eAutonomousObjectiveKind.SoloPve)]
    [TestCase(.199999, eAutonomousObjectiveKind.SoloPve)]
    [TestCase(.20, eAutonomousObjectiveKind.GroupPve)]
    [TestCase(.599999, eAutonomousObjectiveKind.GroupPve)]
    [TestCase(.60, eAutonomousObjectiveKind.RvR)]
    [TestCase(.999999, eAutonomousObjectiveKind.RvR)]
    public void LevelFiftyRollUsesTwentyFortyForty(double roll, eAutonomousObjectiveKind expected) =>
        Assert.That(AutonomousObjectiveAssignments.RollLevelFiftyObjective(new FixedRoll(roll)), Is.EqualTo(expected));

    // Owner 2026-11-14: Linaenisbeth stood alone at the rendezvous for twenty minutes while her seven comrades waited at the keep for her.
    [Test]
    public void ARvrLeaderWhoseEveryComradeWaitsAtTheKeepSettlesAloneAndGoesToFetchThem()
    {
        var recovery = new AutonomousGroupRecoveryState();
        Member[] members = [new(1, 0, true), new(2, 0, true), new(3, 0, true), new(4, 0, true)];
        recovery.Observe(members, true);
        for (int i = 1; i < members.Length; i++) members[i] = members[i] with { Deaths = 1, Returning = true };
        Assert.That(recovery.Observe(members, true), Is.True);

        Member[] settle = AutonomousGroupRecoveryState.SettleSet(members, rvr: true, out int minimum);
        Assert.Multiple(() =>
        {
            Assert.That(settle, Has.Length.EqualTo(1));
            Assert.That(minimum, Is.EqualTo(1));
            Assert.That(recovery.TryComplete(settle, 0, minimum), Is.False);
            Assert.That(recovery.TryComplete(settle, AutonomousGroupRecoveryState.ReadySettleMilliseconds, minimum), Is.True);
        });
    }

    [Test]
    public void TheLeaderStillWaitsWhenTheRestIsNotAllAtTheKeepOrTheGroupIsNotRvrOrIsAPair()
    {
        Member[] oneDead = [new(1, 0, true), new(2, 0, false), new(3, 0, true, Returning: true)];
        Member[] pair = [new(1, 0, true), new(2, 0, true, Returning: true)];
        Member[] allAtKeep = [new(1, 0, true), new(2, 0, true, Returning: true), new(3, 0, true, Returning: true)];
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousGroupRecoveryState.SettleSet(oneDead, true, out int m1), Has.Length.EqualTo(3), "a dead comrade is waited for");
            Assert.That(m1, Is.EqualTo(2));
            Assert.That(AutonomousGroupRecoveryState.SettleSet(pair, true, out int m2), Has.Length.EqualTo(2), "a party of two waits for its comrade");
            Assert.That(m2, Is.EqualTo(2));
            Assert.That(AutonomousGroupRecoveryState.SettleSet(allAtKeep, false, out int m3), Has.Length.EqualTo(3), "not an RvR group");
            Assert.That(m3, Is.EqualTo(2));
        });
    }

    [Test]
    public void TwoOrMoreStandingMembersSettleAsBefore()
    {
        Member[] members = [new(1, 0, true), new(2, 0, true), new(3, 0, true, Returning: true)];
        Member[] settle = AutonomousGroupRecoveryState.SettleSet(members, true, out int minimum);
        Assert.That(settle, Has.Length.EqualTo(2));
        Assert.That(minimum, Is.EqualTo(2));
    }
}
