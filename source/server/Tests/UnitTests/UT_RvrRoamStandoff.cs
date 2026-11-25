using System.Numerics;
using DOL.Database;
using NUnit.Framework;

namespace DOL.GS.Tests;

/// <summary>
/// An enemy keep may be a roam anchor only 2,000 units in front of its
/// outermost gate. Its database centre is often the inner keep, inside the
/// courtyard: Dun Da Behnn's centre is 1,472 units behind its west gate, and
/// the 800/1,200 rings used by siege approaches fall inside it.
/// </summary>
[TestFixture, NonParallelizable]
public class UT_RvrRoamStandoff
{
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
    public void CourtyardPocketIsInsideTheStandoffAndTheAnchorIsNot()
    {
        GameKeep keep = DunDaBehnn();
        Assert.That(AutonomousRvrApproach.IsInsideKeepStandoff(keep, new Vector3(431914, 403727, 4954)), Is.True,
            "Sivildgerd's pocket, 694 units from the centre, is inside the keep");
        Assert.That(AutonomousRvrApproach.IsInsideKeepStandoff(keep, new Vector3(430633, 403986, 4952)), Is.False,
            "2,000 units from the centre, 528 in front of the west gate, is outside");
    }

    [Test]
    public void KeepWithoutDoorsHasNoStandoff()
    {
        var keep = new GameKeep { DBKeep = new DbKeep { KeepID = 999, Region = 200 } };
        Assert.That(AutonomousRvrApproach.FrontGateDistance(keep), Is.Zero);
        Assert.That(AutonomousRvrApproach.IsInsideKeepStandoff(keep, new Vector3(0, 0, 0)), Is.False);
    }
}
