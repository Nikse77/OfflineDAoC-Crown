using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-08: RvR armies muster round a placeholder outside the keep, on a tight spiral of non-overlapping places.</summary>
[TestFixture]
public class UT_ArmyMusterPoints
{
    [Test]
    public void SpiralPlacesNeverOverlapYetStayClose()
    {
        Vector3 center = new(475000, 343000, 4000);
        Vector3[] posts = Enumerable.Range(0, 40).Select(i => ArmyMusterPoints.SpiralPost(center, i)).ToArray();
        float nearest = float.MaxValue;
        for (int i = 0; i < posts.Length; i++)
            for (int j = i + 1; j < posts.Length; j++)
                nearest = System.Math.Min(nearest, Vector2.Distance(new(posts[i].X, posts[i].Y), new(posts[j].X, posts[j].Y)));
        Assert.That(nearest, Is.GreaterThanOrEqualTo(200f), "a group's formation ring is about 180 units across");
        float tenGroups = posts.Take(10).Max(p => Vector2.Distance(new(p.X, p.Y), new(center.X, center.Y)));
        Assert.That(tenGroups, Is.LessThan(420f));
        Assert.That(posts.All(p => p.Z == center.Z), Is.True);
    }

    [Test]
    public void TheFirstPlaceIsTwoThousandUnitsOutFromTheGateOnTheLineFromTheCentre()
    {
        Vector3 center = new(1000, 1000, 50);
        Vector3 gate = new(1000, 2000, 60);
        Assert.That(ArmyMusterPoints.DefaultPoint(center, gate), Is.EqualTo(new Vector3(1000, 4000, 60)));
        Assert.That(ArmyMusterPoints.DefaultPoint(center, null), Is.EqualTo(new Vector3(1000, -1000, 50)), "no gate: straight north");
        Assert.That(ArmyMusterPoints.DefaultPoint(center, center), Is.EqualTo(new Vector3(1000, -1000, 50)));
    }

    [Test]
    public void GroupsTakeConsecutivePlacesAndReuseAFreedOne()
    {
        var indexes = new Dictionary<string, int>();
        var forces = new List<string> { "a", "b", "c" };
        Assert.That(forces.Select(f => AutonomousRvrEventLayer.MusterIndexFor(indexes, forces, f)), Is.EqualTo(new[] { 0, 1, 2 }));
        Assert.That(AutonomousRvrEventLayer.MusterIndexFor(indexes, forces, "b"), Is.EqualTo(1), "a group keeps its place");
        forces.Remove("b");
        forces.Add("d");
        Assert.That(AutonomousRvrEventLayer.MusterIndexFor(indexes, forces, "d"), Is.EqualTo(1), "the place of a group that left is reused");
    }

    [Test]
    public void TheOpeningMusterIsThePortalKeepAbroadAndTheBorderKeepAtHome()
    {
        Assert.That(ArmyMusterPoints.OpeningSite(eRealm.Albion, 200).Key, Is.EqualTo("portal-albion-200"));
        Assert.That(ArmyMusterPoints.OpeningSite(eRealm.Midgard, 1).Key, Is.EqualTo("portal-midgard-1"));
        Assert.That(ArmyMusterPoints.OpeningSite(eRealm.Hibernia, 100).Key, Is.EqualTo("portal-hibernia-100"));
        Assert.That(ArmyMusterPoints.OpeningSite(eRealm.Albion, 1).Key, Is.EqualTo("border-albion"));
        Assert.That(ArmyMusterPoints.OpeningSite(eRealm.Midgard, 100).Key, Is.EqualTo("border-midgard"));
        Assert.That(ArmyMusterPoints.OpeningSite(eRealm.Hibernia, 200).Key, Is.EqualTo("border-hibernia"));
        Assert.That(ArmyMusterPoints.BorderSite(eRealm.Hibernia).Gate, Is.Null, "Druim Ligen: straight north");
    }

    [Test]
    public void ARelicRaidMarchesToTheMusterPointAndArrivesWithinSixHundred()
    {
        var (at, radius) = ArmyMusterPoints.MarchArrival(true, new Vector3(10, 20, 30), new Vector3(1000, 2000, 3000), 11_500);
        Assert.That(at, Is.EqualTo(new Vector3(10, 20, 30)));
        Assert.That(radius, Is.EqualTo(AutonomousRvrEventLayer.RaidLegMusterRadius));
    }

    [Test]
    public void WithoutAPlaceholderOrOutsideARelicRaidTheKeepStays()
    {
        Assert.That(ArmyMusterPoints.MarchArrival(true, null, new Vector3(1000, 2000, 3000), 11_500),
            Is.EqualTo((new Vector3(1000, 2000, 3000), 11_500)));
        Assert.That(ArmyMusterPoints.MarchArrival(false, new Vector3(10, 20, 30), new Vector3(1000, 2000, 3000), 11_500),
            Is.EqualTo((new Vector3(1000, 2000, 3000), 11_500)));
    }
}
