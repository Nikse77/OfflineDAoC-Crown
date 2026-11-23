using System;
using System.Numerics;
using NUnit.Framework;

namespace DOL.GS.Tests;

[TestFixture]
public sealed class UT_AutonomousRouteNudge
{
    private static bool Allowed(bool alive = true, bool mayRelocate = true, bool playerLedGroup = false,
        bool temporaryHelper = false, bool stableTravel = false, bool followingLeader = false, bool holding = false,
        bool raidProtected = false, bool battleground = false, bool dungeon = false, bool assemblyOrRegroup = false) =>
        AutonomousRouteNudgePolicy.CanAttempt(alive, mayRelocate, playerLedGroup, temporaryHelper, stableTravel,
            followingLeader, holding, raidProtected, battleground, dungeon, assemblyOrRegroup);

    [Test]
    public void DistanceGrowsWithEachAttempt()
    {
        Assert.That(AutonomousRouteNudgePolicy.DistanceForAttempt(1), Is.EqualTo(200f));
        Assert.That(AutonomousRouteNudgePolicy.DistanceForAttempt(2), Is.EqualTo(400f));
        Assert.That(AutonomousRouteNudgePolicy.DistanceForAttempt(3), Is.EqualTo(600f));
        Assert.That(AutonomousRouteNudgePolicy.DistanceForAttempt(4), Is.EqualTo(800f));
        Assert.That(AutonomousRouteNudgePolicy.DistanceForAttempt(5), Is.EqualTo(1024f));
    }

    [Test]
    public void AttemptsStopAfterFive()
    {
        Assert.That(AutonomousRouteNudgePolicy.MaxAttempts, Is.EqualTo(5));
        Assert.That(AutonomousRouteNudgePolicy.IntervalMilliseconds, Is.EqualTo(60_000));
        Assert.That(AutonomousRouteNudgePolicy.DistanceForAttempt(0), Is.Zero);
        Assert.That(AutonomousRouteNudgePolicy.DistanceForAttempt(6), Is.Zero);
    }

    [Test]
    public void CanAttemptRequiresMovementAndAnUnprotectedBot()
    {
        Assert.That(Allowed(), Is.True);
        Assert.That(Allowed(alive: false), Is.False);
        Assert.That(Allowed(mayRelocate: false), Is.False);
    }

    [Test]
    public void CanAttemptRejectsEveryProtectedState()
    {
        Assert.That(Allowed(playerLedGroup: true), Is.False);
        Assert.That(Allowed(temporaryHelper: true), Is.False);
        Assert.That(Allowed(stableTravel: true), Is.False);
        Assert.That(Allowed(followingLeader: true), Is.False);
        Assert.That(Allowed(holding: true), Is.False);
        Assert.That(Allowed(raidProtected: true), Is.False);
        Assert.That(Allowed(battleground: true), Is.False);
        Assert.That(Allowed(dungeon: true), Is.False);
        Assert.That(Allowed(assemblyOrRegroup: true), Is.False);
    }

    [Test]
    public void SequenceStopsOnDestinationPocketOrProgress()
    {
        Assert.That(AutonomousRouteNudgePolicy.ShouldStop(false, false, false), Is.False);
        Assert.That(AutonomousRouteNudgePolicy.ShouldStop(true, false, false), Is.True);
        Assert.That(AutonomousRouteNudgePolicy.ShouldStop(false, true, false), Is.True);
        Assert.That(AutonomousRouteNudgePolicy.ShouldStop(false, false, true), Is.True);
    }

    [Test]
    public void SelectsFirstNodeAtOrBeyondDistance()
    {
        Vector3[] nodes = [new(100, 0, 0), new(200, 0, 0), new(300, 0, 0)];

        Assert.That(AutonomousRouteNudgePolicy.TrySelectNode(nodes, Vector3.Zero, 200f, false, out Vector3 node), Is.True);
        Assert.That(node, Is.EqualTo(new Vector3(200, 0, 0)));

        Assert.That(AutonomousRouteNudgePolicy.TrySelectNode(nodes, Vector3.Zero, 250f, false, out node), Is.True);
        Assert.That(node, Is.EqualTo(new Vector3(300, 0, 0)));
    }

    [Test]
    public void SelectsLastNodeOnlyWhenAllowed()
    {
        Vector3[] nodes = [new(100, 0, 0), new(200, 0, 0)];

        Assert.That(AutonomousRouteNudgePolicy.TrySelectNode(nodes, Vector3.Zero, 1_024f, true, out Vector3 node), Is.True);
        Assert.That(node, Is.EqualTo(new Vector3(200, 0, 0)));

        Assert.That(AutonomousRouteNudgePolicy.TrySelectNode(nodes, Vector3.Zero, 1_024f, false, out _), Is.False);
    }

    [Test]
    public void RejectsNodesUnderfoot()
    {
        Vector3[] nodes = [new(10, 0, 0)];

        Assert.That(AutonomousRouteNudgePolicy.TrySelectNode(nodes, Vector3.Zero, 200f, true, out _), Is.False);
        Assert.That(AutonomousRouteNudgePolicy.TrySelectNode(Array.Empty<Vector3>(), Vector3.Zero, 200f, true, out _), Is.False);
        Assert.That(AutonomousRouteNudgePolicy.TrySelectNode(nodes, Vector3.Zero, 0f, true, out _), Is.False);
    }
}
