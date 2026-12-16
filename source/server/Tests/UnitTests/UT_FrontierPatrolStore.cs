using System.Collections.Generic;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-16: frontier patrol points and positive route answers persisted with door fingerprints.</summary>
[TestFixture]
public class UT_FrontierPatrolStore
{
    [SetUp]
    public void Prepare()
    {
        AutonomousFrontierPatrolStore.Configure(null);
        AutonomousFrontierPatrolStore.Clear();
    }

    [Test]
    public void NegativeRouteAnswersAreNeverPersisted()
    {
        Assert.That(AutonomousFrontierPatrolStore.ShouldPersistRouteAnswer(false, true), Is.False);
        Assert.That(AutonomousFrontierPatrolStore.ShouldPersistRouteAnswer(true, false), Is.False);
        Assert.That(AutonomousFrontierPatrolStore.ShouldPersistRouteAnswer(true, true), Is.True);
    }

    [Test]
    public void NegativeRamAnswersStillExpireAfterTenMinutes()
    {
        long tick = 1_000;
        Assert.That(AutonomousRvrPatrolPoints.RouteAnswerValid(false, tick, tick + 1_000, false, true), Is.True);
        Assert.That(AutonomousRvrPatrolPoints.RouteAnswerValid(false, tick, tick + AutonomousRvrPatrolPoints.RouteMemoryMilliseconds - 1, false, true), Is.True);
        Assert.That(AutonomousRvrPatrolPoints.RouteAnswerValid(false, tick, tick + AutonomousRvrPatrolPoints.RouteMemoryMilliseconds, false, true), Is.False,
            "a negative answer still expires after ten minutes");
        Assert.That(AutonomousRvrPatrolPoints.RouteAnswerValid(true, 0, 999_999_999, true, true), Is.True,
            "a positive answer loaded from disk lives while its zone doors match");
        Assert.That(AutonomousRvrPatrolPoints.RouteAnswerValid(true, 0, 999_999_999, true, false), Is.False,
            "a positive loaded answer is ignored when a zone door fingerprint changed");
    }

    [Test]
    public void PointsAndRoutesRoundTripThroughTheFileText()
    {
        var points = new AutonomousFrontierPatrolStore.PointEntry(200, 200, 200, 0,
            new[] { new Vector3(1, 2, 3), new Vector3(4, 5, 6) },
            new[] { new AutonomousFrontierPatrolStore.ZonePrint(200, "DOORFP") });
        var route = new AutonomousFrontierPatrolStore.RouteEntry(200, (int)eRealm.Albion, 200, 200, 3, 0,
            new[] { new AutonomousFrontierPatrolStore.ZonePrint(200, "DOORFP") }, 12345);
        string text = AutonomousFrontierPatrolStore.Serialize("stamp", new[] { points }, new[] { route });
        Assert.That(AutonomousFrontierPatrolStore.TryParse(text, "stamp", out List<AutonomousFrontierPatrolStore.PointEntry> readPoints,
            out List<AutonomousFrontierPatrolStore.RouteEntry> readRoutes), Is.True);
        Assert.That(readPoints, Has.Count.EqualTo(1));
        Assert.That(readPoints[0].Points, Is.EqualTo(points.Points));
        Assert.That(readPoints[0].Zones, Is.EqualTo(points.Zones));
        Assert.That(readRoutes, Has.Count.EqualTo(1));
        Assert.That(readRoutes[0].Region, Is.EqualTo(route.Region));
        Assert.That(readRoutes[0].Realm, Is.EqualTo(route.Realm));
        Assert.That(readRoutes[0].StartZone, Is.EqualTo(route.StartZone));
        Assert.That(readRoutes[0].Zone, Is.EqualTo(route.Zone));
        Assert.That(readRoutes[0].Index, Is.EqualTo(route.Index));
        Assert.That(readRoutes[0].StartCell, Is.EqualTo(route.StartCell));
        Assert.That(readRoutes[0].Zones, Is.EqualTo(route.Zones));
        Assert.That(readRoutes[0].UpdatedUtcTicks, Is.EqualTo(route.UpdatedUtcTicks));
        Assert.That(AutonomousFrontierPatrolStore.TryParse(text, "another stamp", out _, out _), Is.False);
        string oldVersion = text.Replace($"\"Version\":{AutonomousFrontierPatrolStore.FileVersion}", "\"Version\":0");
        Assert.That(AutonomousFrontierPatrolStore.TryParse(oldVersion, "stamp", out _, out _), Is.False);
    }

    [Test]
    public void EntryMatchesChecksTheStoredZoneFingerprints()
    {
        var zones = new[] { new AutonomousFrontierPatrolStore.ZonePrint(200, "DOORFP") };
        Assert.That(AutonomousFrontierPatrolStore.EntryMatches(zones, _ => "DOORFP"), Is.True);
        Assert.That(AutonomousFrontierPatrolStore.EntryMatches(zones, _ => "CHANGED"), Is.False);
        Assert.That(AutonomousFrontierPatrolStore.EntryMatches(zones, _ => "DOORFP"), Is.True);
    }

    [Test]
    public void AtMost512RoutesAreKeptPerAmbushArea()
    {
        var zones = new[] { new AutonomousFrontierPatrolStore.ZonePrint(200, "DOORFP") };
        for (int i = 0; i < AutonomousFrontierPatrolStore.MaxRoutesPerAmbushArea + 1; i++)
            AutonomousFrontierPatrolStore.RememberRoute(new AutonomousFrontierPatrolStore.RouteEntry(200, (int)eRealm.Albion,
                200, 9000, 0, i, zones, i + 1));
        AutonomousFrontierPatrolStore.RouteEntry[] routes = AutonomousFrontierPatrolStore.RoutesSnapshot();
        Assert.That(routes, Has.Length.EqualTo(AutonomousFrontierPatrolStore.MaxRoutesPerAmbushArea));
        Assert.That(System.Array.Exists(routes, route => route.StartCell == 0), Is.False,
            "the oldest ambush route is dropped");
        Assert.That(System.Array.Exists(routes, route => route.StartCell == 512), Is.True);
    }
}
