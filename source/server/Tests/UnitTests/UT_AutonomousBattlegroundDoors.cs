using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_AutonomousBattlegroundDoors
{
    [TestCase(250, true)]
    [TestCase(251, true)]
    [TestCase(252, true)]
    [TestCase(253, true)]
    [TestCase(1, false)]
    [TestCase(100, false)]
    [TestCase(200, false)]
    [TestCase(0, false)]
    public void DoorRuleCoversOnlyBattlegroundRegions(int regionId, bool expected)
    {
        Assert.That(AutonomousBattlegroundDoors.UsesDoorAwarePaths((ushort)regionId, true), Is.EqualTo(expected));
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
}
