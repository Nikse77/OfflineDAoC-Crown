using System;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.UnitTests;
using NUnit.Framework;

namespace DOL.GS.Tests;

/// <summary>
/// A roam anchor is never the keep database centre: an enemy keep is 1,500
/// units beyond its outer gate (the one rams can break), an own keep 400 units
/// outside that gate, both on the centre->gate line. The centre is often the
/// inner keep, inside the courtyard: Dun Da Behnn's centre is 1,472 units
/// behind its west gate, and the 800/1,200 rings used by siege approaches fall
/// inside it.
/// </summary>
[TestFixture, NonParallelizable]
public class UT_RvrRoamStandoff
{
    private static readonly IObjectDatabase Empty = DispatchProxy.Create<IObjectDatabase, UT_UnobservedConcentration.EmptyReads>();
    private sealed class Server : GameServer { protected override IObjectDatabase DataBaseImpl => Empty; }
    private GameServer _previousServer;

    [OneTimeSetUp]
    public void SetUpServer()
    {
        _previousServer = GameServer.Instance;
        GameServer.LoadTestDouble((Server)RuntimeHelpers.GetUninitializedObject(typeof(Server)));
    }

    [OneTimeTearDown]
    public void RestoreServer() => GameServer.LoadTestDouble(_previousServer);
    private sealed class Door : GameKeepDoor
    {
        public override int X { get; set; }
        public override int Y { get; set; }
        public override int Z { get; set; }
        public override bool IsAttackableDoor => true;
    }

    private static GameKeep DunDaBehnn()
    {
        var keep = new GameKeep
        {
            DBKeep = new DbKeep
            {
                KeepID = 104, Name = "Dun Da Behnn", Region = 200,
                X = 432591, Y = 403576, Z = 5000, Realm = 3
            }
        };
        // Outermost attackable gate (west) and the much closer inner door.
        keep.Doors.Add("outer", new Door { X = 431150, Y = 403878, Z = 4952 });
        keep.Doors.Add("inner", new Door { X = 432825, Y = 403562, Z = 5000 });
        return keep;
    }

    [Test]
    public void FrontGateIsTheOutermostAttackableDoor()
    {
        Assert.That(AutonomousRvrApproach.FrontGateDistance(DunDaBehnn()), Is.EqualTo(1472.3).Within(2),
            "the inner door at 234 units must not be mistaken for the front gate");
    }

    [Test]
    public void RoamAnchorIs1500BeyondTheFrontGateOnTheCentreGateLine()
    {
        Vector3 center = new(432591, 403576, 5000);
        Vector3 gate = new(431150, 403878, 4952);
        Assert.That(AutonomousRvrApproach.TryRoamAnchorOnGateLine(center, gate, out Vector3 anchor), Is.True);
        Assert.That(Vector2.Distance(new(anchor.X, anchor.Y), new(gate.X, gate.Y)), Is.EqualTo(1500).Within(1),
            "the anchor is 1,500 units beyond the gate, not from the keep centre");
        Vector2 fromGate = new(anchor.X - gate.X, anchor.Y - gate.Y);
        Vector2 centreToGate = new(gate.X - center.X, gate.Y - center.Y);
        Assert.That(Math.Abs(fromGate.X * centreToGate.Y - fromGate.Y * centreToGate.X) / centreToGate.Length(),
            Is.LessThan(0.05f), "the anchor must stay on the centre->gate line");
        Assert.That(Vector2.Dot(fromGate, centreToGate), Is.GreaterThan(0), "and beyond the gate, not inside the keep");
        Assert.That(Vector2.Distance(new(anchor.X, anchor.Y), new(center.X, center.Y)),
            Is.EqualTo(1472.3 + 1500).Within(2));
    }

    [Test]
    public void OwnRoamAnchorIs400OutsideTheFrontGateOnTheCentreGateLine()
    {
        Vector3 center = new(432591, 403576, 5000);
        Vector3 gate = new(431150, 403878, 4952);
        Assert.That(AutonomousRvrApproach.TryRoamAnchorOnGateLine(center, gate, out Vector3 anchor, 400f), Is.True);
        Assert.That(Vector2.Distance(new(anchor.X, anchor.Y), new(gate.X, gate.Y)), Is.EqualTo(400).Within(1),
            "the own-realm anchor is 400 units outside the gate");
        Vector2 fromGate = new(anchor.X - gate.X, anchor.Y - gate.Y);
        Vector2 centreToGate = new(gate.X - center.X, gate.Y - center.Y);
        Assert.That(Math.Abs(fromGate.X * centreToGate.Y - fromGate.Y * centreToGate.X) / centreToGate.Length(),
            Is.LessThan(0.05f), "the anchor must stay on the centre->gate line");
        Assert.That(Vector2.Dot(fromGate, centreToGate), Is.GreaterThan(0), "outside the gate, not inside the courtyard");
        Assert.That(Vector2.Distance(new(anchor.X, anchor.Y), new(center.X, center.Y)),
            Is.EqualTo(1472.3 + 400).Within(2));
    }

    [Test]
    public void ThirdRealmPatrolAnchorIs2000BeyondTheFrontGateOnTheCentreGateLine()
    {
        Vector3 center = new(432591, 403576, 5000);
        Vector3 gate = new(431150, 403878, 4952);
        Assert.That(AutonomousRvrApproach.TryRoamAnchorOnGateLine(center, gate, out Vector3 anchor,
            AutonomousRvrApproach.ThirdRealmGateStandoff), Is.True);
        Assert.That(Vector2.Distance(new(anchor.X, anchor.Y), new(gate.X, gate.Y)), Is.EqualTo(2000).Within(1),
            "the third-realm anchor is 2,000 units outside the gate");
        Vector2 fromGate = new(anchor.X - gate.X, anchor.Y - gate.Y);
        Vector2 centreToGate = new(gate.X - center.X, gate.Y - center.Y);
        Assert.That(Vector2.Dot(fromGate, centreToGate), Is.GreaterThan(0), "outside the gate, never inside the keep");
    }

    [Test]
    public void RoamPostStampChangesWhenADoorChanges()
    {
        GameKeep keep = DunDaBehnn();
        keep.Doors["outer"].State = eDoorState.Closed;
        long before = AutonomousRvrApproach.RoamPostStamp(keep);
        keep.Doors["outer"].State = eDoorState.Open;
        Assert.That(AutonomousRvrApproach.RoamPostStamp(keep), Is.Not.EqualTo(before));
    }

    [Test]
    public void KeepWithoutAttackableGateHasNoFrontGate()
    {
        var keep = new GameKeep { DBKeep = new DbKeep { KeepID = 999, Region = 200 } };
        Assert.That(AutonomousRvrApproach.FrontGateDistance(keep), Is.Zero);
    }
}
