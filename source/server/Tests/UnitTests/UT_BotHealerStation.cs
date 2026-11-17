using System.Collections.Generic;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_BotHealerStation
{
    private static Vector3 At(float x, float y) => new(x, y, 0);

    [Test]
    public void TheOffensiveSpellsKeepThreeQuartersOfTheManaForTheHeals()
    {
        Assert.That(BotHealerStation.MayCastOffense(75), Is.False);
        Assert.That(BotHealerStation.MayCastOffense(76), Is.True);
        Assert.That(BotHealerStation.MayCastOffense(10), Is.False);
    }

    [Test]
    public void ThreeMembersAreEquidistantFromTheStation()
    {
        var members = new List<Vector3> { At(0, 0), At(400, 0), At(0, 400) };
        Vector3 station = BotHealerStation.Station(members, At(5_000, 5_000))!.Value;
        float a = Vector3.Distance(station, members[0]), b = Vector3.Distance(station, members[1]), c = Vector3.Distance(station, members[2]);
        Assert.That(b, Is.EqualTo(a).Within(1));
        Assert.That(c, Is.EqualTo(a).Within(1));
    }

    [Test]
    public void TheStationIgnoresALoneStraggler()
    {
        var members = new List<Vector3> { At(0, 0), At(400, 0), At(0, 400), At(10_000, 10_000) };
        Vector3 station = BotHealerStation.Station(members, At(5_000, 5_000))!.Value;
        Assert.That(Vector3.Distance(station, At(200, 200)), Is.LessThan(5));
    }

    [Test]
    public void TwoMembersHaveTheirMiddleAndAMemberInsideTheCircleDoesNotMoveIt()
    {
        Assert.That(Vector3.Distance(BotHealerStation.CenterOfSmallestCircle(new[] { At(0, 0), At(600, 0) }), At(300, 0)), Is.LessThan(1));
        Assert.That(Vector3.Distance(BotHealerStation.CenterOfSmallestCircle(new[] { At(0, 0), At(600, 0), At(300, 50) }), At(300, 0)), Is.LessThan(1));
    }

    [Test]
    public void WithTwoEqualClustersTheNearerToTheHealerWins()
    {
        var members = new List<Vector3> { At(0, 0), At(300, 0), At(20_000, 0), At(20_300, 0) };
        Vector3 station = BotHealerStation.Station(members, At(19_000, 0))!.Value;
        Assert.That(station.X, Is.GreaterThan(19_000));
    }

    [Test]
    public void NoMembersMeansNoStation()
    {
        Assert.That(BotHealerStation.Station(new List<Vector3>(), At(0, 0)), Is.Null);
    }

    [Test]
    public void AHealerWithEveryoneInReachStaysWhereItIsWithinWideMargins()
    {
        var members = new List<Vector3> { At(0, 0), At(400, 0), At(0, 400) };
        Vector3 station = BotHealerStation.Station(members, At(900, 0))!.Value;
        Assert.That(BotHealerStation.MustMove(At(900, 0), station, members), Is.False);
    }

    [Test]
    public void AHealerWalksWhenAMemberIsOutOfReachOrItIsFarFromTheMiddle()
    {
        var members = new List<Vector3> { At(0, 0), At(400, 0), At(0, 400), At(2_300, 0) };
        Assert.That(BotHealerStation.MustMove(At(0, 0), At(200, 200), members), Is.True);
        var close = new List<Vector3> { At(0, 0), At(400, 0) };
        Assert.That(BotHealerStation.MustMove(At(3_000, 0), At(200, 0), close), Is.True);
    }

    [Test]
    public void TheWalkEndsNearTheMiddleWithEveryoneInReach()
    {
        var members = new List<Vector3> { At(0, 0), At(400, 0) };
        Assert.That(BotHealerStation.Arrived(At(300, 0), At(200, 0), members), Is.True);
        Assert.That(BotHealerStation.Arrived(At(1_000, 0), At(200, 0), members), Is.False);
    }

    [Test]
    public void HitInMeleeTheWeaponIsOutOnlyWhenNoInstantHealWentOff()
    {
        Assert.That(BotHealerStation.DrawsWeapon(true, false), Is.True);
        Assert.That(BotHealerStation.DrawsWeapon(true, true), Is.False);
        Assert.That(BotHealerStation.DrawsWeapon(false, false), Is.False);
    }

    [Test]
    public void AQuietPartyIsToppedUpBelowNinetyNinePercent()
    {
        Assert.That(BotHealerStation.TopUpBelowPercent, Is.EqualTo(99));
    }
}
