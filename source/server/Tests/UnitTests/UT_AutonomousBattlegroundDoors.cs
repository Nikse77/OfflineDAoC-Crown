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
}
