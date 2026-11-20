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

    // Owner 2026-11-20: the healer stands on a ring of 1,500 units around the middle of the party's core, plus or minus 250.
    [Test]
    public void AHealerInsideTheRingWithEveryoneInReachStaysWhereItIs()
    {
        var members = new List<Vector3> { At(0, 0), At(400, 0), At(0, 400) };
        Vector3 middle = BotHealerStation.Station(members, At(1_500, 0))!.Value;
        Assert.That(BotHealerStation.MustMove(At(middle.X + 1_250, middle.Y), middle, members), Is.False);
        Assert.That(BotHealerStation.MustMove(At(middle.X + 1_750, middle.Y), middle, members), Is.False);
    }

    [Test]
    public void AHealerWalksWhenItIsInsideOrOutsideTheRing()
    {
        var members = new List<Vector3> { At(0, 0), At(400, 0) };
        Vector3 middle = At(200, 0);
        Assert.That(BotHealerStation.MustMove(At(200 + 1_249, 0), middle, members), Is.True);
        Assert.That(BotHealerStation.MustMove(At(200 + 1_751, 0), middle, members), Is.True);
        Assert.That(BotHealerStation.MustMove(At(200, 100), middle, members), Is.True);
    }

    [Test]
    public void AHealerOnItsRingWalksWhenAMemberIsOutOfReach()
    {
        var members = new List<Vector3> { At(0, 0), At(400, 0), At(-800, 0) };
        // On the ring, 1,500 from the middle, the far member (at -800) is 2,500 from the healer: out of the 2,400 reach.
        Assert.That(BotHealerStation.MustMove(At(1_700, 0), At(200, 0), members), Is.True);
        Assert.That(BotHealerStation.MustMove(At(1_700, 0), At(200, 0), new List<Vector3> { At(0, 0), At(400, 0) }), Is.False);
    }

    [Test]
    public void TheHeightDoesNotCountForTheRing()
    {
        var members = new List<Vector3> { new(0, 0, 0), new(400, 0, 0) };
        Assert.That(BotHealerStation.MustMove(new Vector3(1_700, 0, 900), new Vector3(200, 0, 0), members), Is.False);
    }

    [Test]
    public void TheWalkEndsAsSoonAsTheHealerIsInsideTheRing()
    {
        var members = new List<Vector3> { At(0, 0), At(400, 0) };
        Assert.That(BotHealerStation.Arrived(At(200 + 1_300, 0), At(200, 0), members), Is.True);
        Assert.That(BotHealerStation.Arrived(At(200 + 3_000, 0), At(200, 0), members), Is.False);
    }

    [Test]
    public void TheSpotIsOnTheRingOnTheSideWhereTheHealerStands()
    {
        Vector3 spot = BotHealerStation.Spot(At(200, 0), At(200, 3_000), null);
        Assert.That(spot.X, Is.EqualTo(200f).Within(0.01f));
        Assert.That(spot.Y, Is.EqualTo(1_500f).Within(0.01f));
    }

    [Test]
    public void AHealerAtTheMiddleGoesToTheSideAwayFromTheEnemy()
    {
        Vector3 spot = BotHealerStation.Spot(At(0, 0), At(10, 0), At(3_000, 0));
        Assert.That(spot.X, Is.EqualTo(-1_500f).Within(0.01f));
        Assert.That(spot.Y, Is.EqualTo(0f).Within(0.01f));
    }

    [Test]
    public void AHealerAtTheMiddleWithNoEnemyGoesWest()
    {
        Vector3 spot = BotHealerStation.Spot(At(0, 0), At(0, 0), null);
        Assert.That(spot.X, Is.EqualTo(-1_500f).Within(0.01f));
    }

    [Test]
    public void TheCoreIsTheMembersWithin2000OfOneAnother()
    {
        Assert.That(BotHealerStation.ClusterRadius, Is.EqualTo(2_000));
        var members = new List<Vector3> { At(0, 0), At(1_900, 0), At(10_000, 0) };
        Vector3 middle = BotHealerStation.Station(members, At(0, 0))!.Value;
        Assert.That(middle.X, Is.EqualTo(950f).Within(1));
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
