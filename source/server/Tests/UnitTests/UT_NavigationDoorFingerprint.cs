using System;
using System.Linq;
using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-16: door fingerprint per zone, using the navmesh blocking-door rule.</summary>
[TestFixture]
public class UT_NavigationDoorFingerprint
{
    private sealed class TestDoor : GameDoorBase
    {
        public override eDoorState State { get; set; }
        public bool Interactive { get; set; }
        public override bool CanBeOpenedViaInteraction => Interactive;
    }

    [Test]
    public void SameStatesInAnyOrderGiveTheSameFingerprint()
    {
        var doors = new[] { (1001, true), (1002, false), (1003, true) };
        Assert.That(NavigationDoorFingerprint.Compute(doors.Reverse()),
            Is.EqualTo(NavigationDoorFingerprint.Compute(doors)));
    }

    [Test]
    public void OpeningADoorChangesTheFingerprint()
    {
        Assert.That(NavigationDoorFingerprint.Compute(new[] { (1001, false) }),
            Is.Not.EqualTo(NavigationDoorFingerprint.Compute(new[] { (1001, true) })));
    }

    [Test]
    public void ClosingTheDoorAgainRestoresTheSameFingerprint()
    {
        string closed = NavigationDoorFingerprint.Compute(new[] { (1001, true) });
        string open = NavigationDoorFingerprint.Compute(new[] { (1001, false) });
        Assert.That(NavigationDoorFingerprint.Compute(new[] { (1001, true) }), Is.EqualTo(closed));
        Assert.That(open, Is.Not.EqualTo(closed));
    }

    [Test]
    public void AZoneWithoutDoorsHasAFixedFingerprint()
    {
        string empty = NavigationDoorFingerprint.Compute(Array.Empty<(int, bool)>());
        Assert.That(empty, Is.Not.Null.And.Length.EqualTo(64));
        Assert.That(NavigationDoorFingerprint.Compute(Enumerable.Empty<(int, bool)>()), Is.EqualTo(empty));
    }

    [Test]
    public void RepeatedDoorIdsAreOrderedByBlockingToo()
    {
        var doors = new[] { (7, true), (7, false) };
        Assert.That(NavigationDoorFingerprint.Compute(doors.Reverse()),
            Is.EqualTo(NavigationDoorFingerprint.Compute(doors)));
    }

    [Test]
    public void AnInteractiveDoorChangingStateDoesNotChangeTheFingerprint()
    {
        var door = (TestDoor)RuntimeHelpers.GetUninitializedObject(typeof(TestDoor));
        door.DoorId = 77;
        door.Interactive = true;
        door.State = eDoorState.Open;
        var open = new[] { (door.DoorId, LocalPathfindingMgr.IsBlockingDoor(door)) };
        door.State = eDoorState.Closed;
        var closed = new[] { (door.DoorId, LocalPathfindingMgr.IsBlockingDoor(door)) };
        Assert.That(LocalPathfindingMgr.IsBlockingDoor(door), Is.False);
        Assert.That(NavigationDoorFingerprint.Compute(closed), Is.EqualTo(NavigationDoorFingerprint.Compute(open)));
    }

    [Test]
    public void AClosedNonInteractiveDoorIsBlocking()
    {
        var door = (TestDoor)RuntimeHelpers.GetUninitializedObject(typeof(TestDoor));
        door.State = eDoorState.Closed;
        Assert.That(LocalPathfindingMgr.IsBlockingDoor(door), Is.True);
        door.State = eDoorState.Open;
        Assert.That(LocalPathfindingMgr.IsBlockingDoor(door), Is.False);
    }
}
