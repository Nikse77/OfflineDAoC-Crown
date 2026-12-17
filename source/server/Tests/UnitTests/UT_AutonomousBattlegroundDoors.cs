using System;
using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Keeps;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_AutonomousBattlegroundDoors
{
    [Test]
    public void ADoorApproachAnswerIsSharedForSixtySecondsWithinOneCell()
    {
        // Owner 2026-12-17: stormers of one realm on the same side of the walls share the door approach search.
        AutonomousBattlegroundDoors.ForgetDoorApproaches();
        var here = AutonomousBattlegroundDoors.DoorApproachKey.For(1, eRealm.Albion, false, new Vector3(1000, 2000, 0), true, false);
        var sameCell = AutonomousBattlegroundDoors.DoorApproachKey.For(1, eRealm.Albion, false, new Vector3(1100, 2200, 50), true, false);
        var otherCell = AutonomousBattlegroundDoors.DoorApproachKey.For(1, eRealm.Albion, false, new Vector3(1300, 2000, 0), true, false);
        var inside = AutonomousBattlegroundDoors.DoorApproachKey.For(1, eRealm.Albion, true, new Vector3(1000, 2000, 0), true, false);
        var otherRealm = AutonomousBattlegroundDoors.DoorApproachKey.For(1, eRealm.Midgard, false, new Vector3(1000, 2000, 0), true, false);
        var brokenDoor = AutonomousBattlegroundDoors.DoorApproachKey.For(1, eRealm.Albion, false, new Vector3(1000, 2000, 0), false, false);
        Assert.That(sameCell, Is.EqualTo(here));
        Assert.That(otherCell, Is.Not.EqualTo(here));
        Assert.That(inside, Is.Not.EqualTo(here));
        Assert.That(otherRealm, Is.Not.EqualTo(here));
        Assert.That(brokenDoor, Is.Not.EqualTo(here));

        var spot = new Vector3(5, 6, 7);
        AutonomousBattlegroundDoors.RememberDoorApproach(here, true, spot, 1_000);
        Assert.That(AutonomousBattlegroundDoors.TryRecallDoorApproach(sameCell, 1_000 + 59_999, out bool found, out Vector3 recalled), Is.True);
        Assert.That(found, Is.True);
        Assert.That(recalled, Is.EqualTo(spot));
        Assert.That(AutonomousBattlegroundDoors.TryRecallDoorApproach(here, 1_000 + 60_000, out _, out _), Is.False, "expired");

        AutonomousBattlegroundDoors.RememberDoorApproach(otherCell, false, spot, 1_000);
        Assert.That(AutonomousBattlegroundDoors.TryRecallDoorApproach(otherCell, 2_000, out found, out recalled), Is.True);
        Assert.That(found, Is.False);
        Assert.That(recalled, Is.EqualTo(default(Vector3)));
        AutonomousBattlegroundDoors.ForgetDoorApproaches();
    }

    [TestCase(250, true)]
    [TestCase(251, true)]
    [TestCase(252, true)]
    [TestCase(253, true)]
    [TestCase(165, true)]
    [TestCase(1, false)]
    [TestCase(100, false)]
    [TestCase(200, false)]
    [TestCase(0, false)]
    public void DoorRuleCoversOnlyBattlegroundRegions(int regionId, bool expected)
    {
        Assert.That(AutonomousBattlegroundDoors.UsesDoorAwarePaths((ushort)regionId, true), Is.EqualTo(expected));
    }

    [TestCase("rvr-keep-104", 200, true)]
    [TestCase("rvr-keep-104", 1, true)]
    [TestCase("rvr-keep-104", 100, true)]
    [TestCase("rvr-keep-104", 250, false)]
    [TestCase("rvr-keep-104", 165, false)]
    [TestCase("rvr-keep-patrol", 1, false)]
    [TestCase("rvr-keep-", 1, false)]
    [TestCase("rvr-camp-patrol-200-210-10", 200, false)]
    [TestCase(null, 200, false)]
    public void OnlyAFrontierKeepObjectiveUsesTheDoorRule(string id, int regionId, bool expected)
    {
        Assert.That(AutonomousWorldBotController.IsFrontierKeepObjectiveId(id, (ushort)regionId),
            Is.EqualTo(expected));
    }

    [Test]
    public void NonBattlegroundActorsKeepTheSharedProvider()
    {
        Assert.That(AutonomousBattlegroundDoors.UsesDoorAwarePaths(1, false), Is.False);
        Assert.That(AutonomousBattlegroundDoors.UsesDoorAwarePaths(250, false), Is.False);
        Assert.That(AutonomousBattlegroundDoors.PathfindingFor(null), Is.SameAs(PathfindingProvider.Instance));
    }

    [Test]
    public void AttackLineOfSightIsNullSafe()
    {
        Assert.That(AutonomousBattlegroundDoors.BlocksAttack(null, null), Is.False);
        Assert.That(AutonomousBattlegroundDoors.ClosedDoorBlocks(null, null), Is.False);
        Assert.That(AutonomousBattlegroundDoors.BlocksTeleportDoorLine(null, null), Is.False);
    }

    private static void SetBrains(GameNPC npc, object brain)
    {
        typeof(GameNPC).GetField("m_brains", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(npc, new ArrayList());
        if (brain != null)
            typeof(GameNPC).GetField("m_ownBrain", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(npc, brain);
    }

    [Test]
    public void AutonomousBotPetsFollowTheDoorRuleButPlayerPetsDoNot()
    {
        var bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
        typeof(GameBot).GetProperty(nameof(GameBot.IsAutonomousWorldBot))!.SetValue(bot, true);
        SetBrains(bot, null);
        var pet = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        SetBrains(pet, new ControlledMobBrain(bot) { Body = pet });
        var player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        var playerPet = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        SetBrains(playerPet, new ControlledMobBrain(player) { Body = playerPet });

        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBattlegroundDoors.BelongsToAutonomousBot(bot), Is.True);
            Assert.That(AutonomousBattlegroundDoors.BelongsToAutonomousBot(pet), Is.True);
            Assert.That(AutonomousBattlegroundDoors.BelongsToAutonomousBot(playerPet), Is.False);
            Assert.That(AutonomousBattlegroundDoors.BelongsToAutonomousBot(null), Is.False);
        });
    }

    [Test]
    public void CompanionBotsAndTheirPetsFollowTheBattlegroundDoorRule()
    {
        var companion = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
        typeof(GameBot).GetProperty(nameof(GameBot.IsTemporaryGroupHelper))!.SetValue(companion, true);
        SetBrains(companion, null);
        var pet = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        SetBrains(pet, new ControlledMobBrain(companion) { Body = pet });
        var player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        var playerPet = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        SetBrains(playerPet, new ControlledMobBrain(player) { Body = playerPet });

        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBattlegroundDoors.BelongsToBattlegroundBot(companion), Is.True);
            Assert.That(AutonomousBattlegroundDoors.BelongsToBattlegroundBot(pet), Is.True);
            Assert.That(AutonomousBattlegroundDoors.BelongsToBattlegroundBot(playerPet), Is.False);
        });
    }

    [TestCase((int)eRealm.Hibernia, (int)eRealm.Hibernia, true, true, false, true, TestName = "Own closed door")]
    [TestCase((int)eRealm.Albion, (int)eRealm.Hibernia, true, true, false, false, TestName = "Enemy closed gate")]
    [TestCase((int)eRealm.Albion, (int)eRealm.Hibernia, true, false, false, true, TestName = "Enemy broken gate")]
    [TestCase((int)eRealm.Albion, (int)eRealm.Hibernia, false, false, false, false, TestName = "Enemy closed postern")]
    [TestCase((int)eRealm.Albion, (int)eRealm.Hibernia, true, true, true, true, TestName = "Enemy gate standing open")]
    public void DoorPolicyIsRealmAndStateAware(int bot, int door, bool attackable, bool alive, bool open, bool expected)
    {
        Assert.That(AutonomousBattlegroundDoors.DoorIsPassable((eRealm)bot, (eRealm)door, attackable, alive, open),
            Is.EqualTo(expected));
    }

    [TestCase(640, 1, 640, TestName = "Frontier wide match remains on the outer main gate")]
    [TestCase(640, 2, 128, TestName = "Frontier wide match does not cover the inner keep door")]
    [TestCase(256, 1, 256, TestName = "Battleground main gate keeps its 256 match")]
    [TestCase(256, 2, 256, TestName = "Battleground inner door keeps its 256 match")]
    public void WideFrontierDoorMatchIsScopedToTheOuterGate(int configured, int doorNumber, int expected)
    {
        Assert.That(AutonomousBattlegroundDoors.DoorMatchRadius(configured, doorNumber), Is.EqualTo(expected));
    }

    [TestCase(true, 4000f, false, false, true, TestName = "Frontier portal gate away from the objective keeps the shared route")]
    [TestCase(true, 0f, false, false, false, TestName = "Frontier door polygon at the objective stays closed without a keep door")]
    [TestCase(false, 0f, false, false, false, TestName = "Battleground door polygon without a keep door stays closed")]
    [TestCase(false, 4000f, false, false, false, TestName = "Battleground door polygon stays closed away from the keep")]
    [TestCase(true, 0f, true, true, true, TestName = "Frontier passable target door")]
    [TestCase(true, 0f, true, false, false, TestName = "Frontier closed target door")]
    public void DoorPolygonRuleIsScopedToTheFrontierObjective(bool frontier, float distance, bool keepDoorAtNode,
        bool keepDoorPassable, bool expected)
    {
        var keep = new GameKeep
        {
            DBKeep = new DbKeep { KeepID = 50, Region = 1, X = 1_000, Y = 2_000 }
        };
        Vector3 node = new(1_000 + distance, 2_000, 0);
        Assert.That(AutonomousBattlegroundDoors.IsPassableDoorNode(frontier, keep, node,
            keepDoorAtNode, keepDoorPassable), Is.EqualTo(expected));
    }

    [TestCase(true, TestName = "Battleground open map door passes")]
    [TestCase(false, TestName = "Battleground closed map door stays closed")]
    public void ABattlegroundMapDoorIsPassableOnlyWhenOpen(bool openMapDoor)
    {
        Assert.That(AutonomousBattlegroundDoors.IsPassableDoorNode(false, null, Vector3.Zero,
            keepDoorAtNode: false, keepDoorPassable: false, openMapDoorAtNode: openMapDoor),
            Is.EqualTo(openMapDoor));
    }

    [TestCase(true, false, true, TestName = "Standing closed door blocks sight")]
    [TestCase(true, true, false, TestName = "Open door lets sight through")]
    [TestCase(false, false, false, TestName = "Destroyed door lets sight through")]
    [TestCase(false, true, false, TestName = "Open and destroyed door lets sight through")]
    public void ClosedDoorBlocksSightUnlessOpenOrDestroyed(bool alive, bool open, bool expected)
    {
        Assert.That(AutonomousBattlegroundDoors.DoorBlocksSight(alive, open), Is.EqualTo(expected));
    }

    private static bool CrossesDoorPlane(int doorNumber, ushort heading, double doorX, double doorY,
        double keepX, double keepY, double ax, double ay, double bx, double by)
    {
        Assert.That(AutonomousBattlegroundDoors.TryDoorOutwardNormal(doorNumber, heading, doorX, doorY, keepX, keepY,
            out double nx, out double ny), Is.True);
        return AutonomousBattlegroundDoors.IsOutsideDoorPlane(ax, ay, doorX, doorY, nx, ny) !=
            AutonomousBattlegroundDoors.IsOutsideDoorPlane(bx, by, doorX, doorY, nx, ny);
    }

    // Owner 2026-12-05: real DB rows. The tower stairs to the lord pass 82-94 units from the closed
    // tower-to-wall doors; with the keep-centre normal they read as through-door crossings and the
    // bot view returned NoPathFound until those doors fell.
    [TestCase(3, (ushort)148, 581863, 365581, 582364, 365512, 581850, 365488, 581853, 365466,
        TestName = "Caer Sursbrooke stair landing beside 14078603 is not a crossing")]
    [TestCase(4, (ushort)4080, 396360, 400137, 397098, 399736, 396298, 400054, 396390, 400052,
        TestName = "Dun nGed stair beside 212006304 is not a crossing")]
    [TestCase(6, (ushort)1993, 396359, 399353, 397098, 399736, 396390, 399436, 396298, 399434,
        TestName = "Dun nGed stair beside 212006306 is not a crossing")]
    public void TowerStairsBesideASideDoorDoNotCrossIt(int doorNumber, ushort heading, double doorX, double doorY,
        double keepX, double keepY, double ax, double ay, double bx, double by)
    {
        Assert.That(CrossesDoorPlane(doorNumber, heading, doorX, doorY, keepX, keepY, ax, ay, bx, by), Is.False);
    }

    [TestCase(3, (ushort)148, 581863, 365581, 582364, 365512, 581863, 365481, 581863, 365681,
        TestName = "A walk through 14078603 still crosses it")]
    [TestCase(6, (ushort)1993, 396359, 399353, 397098, 399736, 396359, 399453, 396359, 399253,
        TestName = "A walk through 212006306 still crosses it")]
    [TestCase(2, (ushort)1022, 396870, 399746, 397098, 399736, 396970, 399746, 396770, 399746,
        TestName = "A walk through Dun nGed's keep door still crosses it")]
    public void AWalkThroughASideDoorStillCrossesIt(int doorNumber, ushort heading, double doorX, double doorY,
        double keepX, double keepY, double ax, double ay, double bx, double by)
    {
        Assert.That(CrossesDoorPlane(doorNumber, heading, doorX, doorY, keepX, keepY, ax, ay, bx, by), Is.True);
    }

    [Test]
    public void SideDoorNormalPointsAwayFromTheKeepCentre()
    {
        // 14078603 faces north/south; its outward side is the one away from the keep centre.
        Assert.That(AutonomousBattlegroundDoors.TryDoorOutwardNormal(3, 148, 581863, 365581, 582364, 365512,
            out double nx, out double ny), Is.True);
        Assert.That(nx * (581863 - 582364) + ny * (365581 - 365512), Is.GreaterThan(0));
        Assert.That(Math.Abs(ny), Is.GreaterThan(Math.Abs(nx)));
    }

    [Test]
    public void OuterGateKeepsTheKeepCentreNormal()
    {
        Assert.That(AutonomousBattlegroundDoors.TryDoorOutwardNormal(1, 2047, 582670, 366981, 582364, 365512,
            out double nx, out double ny), Is.True);
        double length = Math.Sqrt(306.0 * 306.0 + 1469.0 * 1469.0);
        Assert.That(nx, Is.EqualTo(306.0 / length).Within(1e-9));
        Assert.That(ny, Is.EqualTo(1469.0 / length).Within(1e-9));
    }

    [Test]
    public void DoorAtTheKeepCentreHasNoPlane()
    {
        Assert.That(AutonomousBattlegroundDoors.TryDoorOutwardNormal(2, 0, 100, 100, 100, 100, out _, out _), Is.False);
    }

    [TestCase(true, false, false, true, TestName = "A move in through a closed door plane is blocked")]
    [TestCase(false, true, false, false, TestName = "A move out through a closed door plane is not blocked")]
    [TestCase(true, true, false, false, TestName = "A move on the outer side is not blocked")]
    [TestCase(false, false, false, false, TestName = "A move on the inner side is not blocked")]
    [TestCase(true, false, true, true, TestName = "Sight in through a closed door is blocked")]
    [TestCase(false, true, true, true, TestName = "Sight out through a closed door is blocked")]
    [TestCase(true, true, true, false, TestName = "Sight on one side is not blocked")]
    public void AMoveIsJudgedInwardAndSightBothWays(bool actorOutside, bool targetOutside, bool forSight, bool expected)
    {
        Assert.That(AutonomousBattlegroundDoors.BlocksCrossing(actorOutside, targetOutside, forSight), Is.EqualTo(expected));
    }

    // Owner 2026-12-06: Caer Boldiam (keep 53), outer gate 14078501 at 624177,407830, keep at 623650,406481.
    // Midgard attackers walking from the flanks to the siege spots in front of the gate stood still for
    // minutes: the gate plane puts the ground outside the walls beside the gatehouse on its inner side.
    private static bool BoldiamGateBlocks(double ax, double ay, double bx, double by, bool forSight)
    {
        Assert.That(AutonomousBattlegroundDoors.TryDoorOutwardNormal(1, 0, 624177, 407830, 623650, 406481,
            out double nx, out double ny), Is.True);
        return AutonomousBattlegroundDoors.BlocksCrossing(
            AutonomousBattlegroundDoors.IsOutsideDoorPlane(ax, ay, 624177, 407830, nx, ny),
            AutonomousBattlegroundDoors.IsOutsideDoorPlane(bx, by, 624177, 407830, nx, ny), forSight);
    }

    [TestCase(622387, 407379, 623931, 408355, TestName = "Boldiam west flank to the gate front is not blocked")]
    [TestCase(624709, 406323, 624657, 408071, TestName = "Boldiam east flank to the gate front is not blocked")]
    [TestCase(624587, 407552, 624554, 407827, TestName = "Boldiam leg up the side of the gatehouse is not blocked")]
    public void AWalkFromTheFlankToTheGateFrontIsNotBlocked(double ax, double ay, double bx, double by)
    {
        Assert.That(BoldiamGateBlocks(ax, ay, bx, by, forSight: false), Is.False);
        Assert.That(BoldiamGateBlocks(ax, ay, bx, by, forSight: true), Is.True, "sight still crosses the plane");
    }

    [TestCase(624169, 407845, 624166, 407821, TestName = "A walk in through Boldiam's closed gate is blocked")]
    [TestCase(624500, 407950, 624450, 407700, TestName = "A walk in past Boldiam's gate jamb is blocked")]
    public void AWalkInPastTheClosedGateIsStillBlocked(double ax, double ay, double bx, double by)
    {
        Assert.That(BoldiamGateBlocks(ax, ay, bx, by, forSight: false), Is.True);
    }

    // Owner 2026-12-08: Dun Lamfhota's closed upper door 9 sits 368 above the gatehouse floor. A frontier move ignores it;
    // a real crossing (within 67 on every frontier keep) and every sight line keep their checks.
    [TestCase(false, true, 368, false, TestName = "A frontier walk under the upper door 9 does not cross it")]
    [TestCase(false, true, 67, true, TestName = "A frontier walk through a door on a ramp crosses it")]
    [TestCase(true, true, 368, true, TestName = "A frontier sight line past the upper door still counts it")]
    [TestCase(false, false, 368, true, TestName = "A battleground walk keeps the wide height match")]
    public void DoorHeightToleranceByUse(bool forSight, bool frontier, int gap, bool counts)
    {
        Assert.That(gap <= AutonomousBattlegroundDoors.DoorHeightTolerance(forSight, frontier), Is.EqualTo(counts));
    }
}
