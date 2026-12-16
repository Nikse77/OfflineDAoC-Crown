using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS;
using DOL.GS.Movement;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-16: stable-route candidate memory, signature including ticket routes and disk store.</summary>
[TestFixture]
public class UT_StableCandidateStore
{
    private static PathPoint Route(int secondX)
    {
        var first = new PathPoint(0, 0, 0, 1500, EPathType.Once);
        first.Next = new PathPoint(secondX, 0, 0, 1500, EPathType.Once)
        {
            Prev = first,
        };
        return first;
    }

    private static AutonomousStableRoutePlanner.StableMasterSignature Master(string routeHash) =>
        new("master-1", 100, 200, 300, 192,
            new[] { new AutonomousStableRoutePlanner.StableTicketSignature("ticket-1", "Ticket", 10, 40, routeHash) });

    [Test]
    public void AModifiedTicketRouteChangesTheNetworkSignature()
    {
        string first = AutonomousStableRoutePlanner.RouteSignature(Route(1000));
        string second = AutonomousStableRoutePlanner.RouteSignature(Route(1200));
        Assert.That(second, Is.Not.EqualTo(first));
        Assert.That(AutonomousStableRoutePlanner.StableNetworkSignature(new[] { Master(first) }),
            Is.Not.EqualTo(AutonomousStableRoutePlanner.StableNetworkSignature(new[] { Master(second) })));
        Assert.That(AutonomousStableRoutePlanner.StableNetworkSignature(new[] { Master(first) }),
            Is.EqualTo(AutonomousStableRoutePlanner.StableNetworkSignature(new[] { Master(first) })));
    }

    [Test]
    public void AValidMemoryDoesNotRecomputeTheSignature()
    {
        var cache = new AutonomousStableCandidateCache<string>();
        DateTime now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        TimeSpan lifetime = TimeSpan.FromMinutes(5);
        var saved = new AutonomousStableCandidateCache<string>.Slot(DateTime.MinValue, "sig", Array.Empty<string>(),
            new[] { "cached" });
        int signatures = 0, zones = 0, builds = 0;
        var signature = "sig";
        string[] Get()
        {
            return cache.Get(1, eRealm.Albion, now, lifetime,
                loadSaved: () => saved,
                signatureOf: () => { signatures++; return signature; },
                zonesStillMatch: _ => { zones++; return true; },
                rebuild: () => { builds++; return (new[] { "rebuilt" }, Array.Empty<string>()); },
                remember: (_, _, _) => { });
        }

        // First use after disk load validates signature and doors once.
        Assert.That(Get(), Is.EqualTo(new[] { "cached" }));
        Assert.That((signatures, zones, builds), Is.EqualTo((1, 1, 0)));
        // While the RAM entry is valid nothing is recomputed.
        now = now.AddMinutes(1);
        Assert.That(Get(), Is.EqualTo(new[] { "cached" }));
        Assert.That((signatures, zones, builds), Is.EqualTo((1, 1, 0)),
            "a valid RAM entry must not recompute the signature");
        // At expiry the same signature renews the entry without rebuilding.
        now = now.AddMinutes(5);
        Assert.That(Get(), Is.EqualTo(new[] { "cached" }));
        Assert.That((signatures, zones, builds), Is.EqualTo((2, 2, 0)));
        // A changed signature rebuilds (zone doors are not checked when the signature already differs).
        now = now.AddMinutes(5);
        signature = "sig2";
        Assert.That(Get(), Is.EqualTo(new[] { "rebuilt" }));
        Assert.That((signatures, zones, builds), Is.EqualTo((3, 2, 1)));
    }

    [Test]
    public void AnEmptyBuildIsRetriedAtExpiryAndNotRemembered()
    {
        var cache = new AutonomousStableCandidateCache<string>();
        DateTime now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        TimeSpan lifetime = TimeSpan.FromMinutes(5);
        int signatures = 0, builds = 0, remembered = 0;
        string[] Get() => cache.Get(1, eRealm.Albion, now, lifetime, () => null,
            () => { signatures++; return "sig"; }, _ => true,
            () => { builds++; return (Array.Empty<string>(), Array.Empty<string>()); },
            (_, _, _) => remembered++);
        Get();
        Get();
        Assert.That((signatures, builds, remembered), Is.EqualTo((1, 1, 0)));
        now = now.AddMinutes(5);
        Get();
        Assert.That((signatures, builds, remembered), Is.EqualTo((2, 2, 0)),
            "an empty candidate list is retried at expiry and never saved");
    }

    [Test]
    public void CandidatesRoundTripThroughTheFileText()
    {
        var candidate = new AutonomousStableCandidateStore.StoredCandidate("master-1", "ticket-1", 1, 2, 3, 45.5,
            4, 5, 6, 7, 8, 9);
        var entry = new AutonomousStableCandidateStore.Entry(100, eRealm.Albion, "SIG",
            new[] { new AutonomousStableCandidateStore.ZonePrint(11, "DOORFP") }, new[] { candidate });
        string text = AutonomousStableCandidateStore.Serialize("stamp", new[] { entry });
        Assert.That(AutonomousStableCandidateStore.TryParse(text, "stamp", out List<AutonomousStableCandidateStore.Entry> read), Is.True);
        Assert.That(read, Has.Count.EqualTo(1));
        Assert.That(read[0].Region, Is.EqualTo(entry.Region));
        Assert.That(read[0].Realm, Is.EqualTo(entry.Realm));
        Assert.That(read[0].Signature, Is.EqualTo(entry.Signature));
        Assert.That(read[0].Zones, Is.EqualTo(entry.Zones));
        Assert.That(read[0].Candidates, Is.EqualTo(entry.Candidates));
    }

    [Test]
    public void AFileForAnotherNavmeshOrVersionIsIgnored()
    {
        var entry = new AutonomousStableCandidateStore.Entry(100, eRealm.Albion, "SIG",
            new[] { new AutonomousStableCandidateStore.ZonePrint(11, "DOORFP") },
            new[] { new AutonomousStableCandidateStore.StoredCandidate("m", "t", 1, 2, 3, 4, 5, 6, 7, 8, 9, 10) });
        string text = AutonomousStableCandidateStore.Serialize("stamp", new[] { entry });
        Assert.That(AutonomousStableCandidateStore.TryParse(text, "another stamp", out _), Is.False);
        string oldVersion = text.Replace($"\"Version\":{AutonomousStableCandidateStore.FileVersion}", "\"Version\":0");
        Assert.That(AutonomousStableCandidateStore.TryParse(oldVersion, "stamp", out _), Is.False);
    }

    [Test]
    public void ACandidateEntryIsValidOnlyWhileItsZoneDoorFingerprintMatches()
    {
        var entry = new AutonomousStableCandidateStore.Entry(100, eRealm.Albion, "SIG",
            new[] { new AutonomousStableCandidateStore.ZonePrint(11, "DOORFP") },
            new[] { new AutonomousStableCandidateStore.StoredCandidate("m", "t", 1, 2, 3, 4, 5, 6, 7, 8, 9, 10) });
        Assert.That(AutonomousStableCandidateStore.EntryMatches(entry, _ => "DOORFP"), Is.True);
        Assert.That(AutonomousStableCandidateStore.EntryMatches(entry, _ => "CHANGED"), Is.False);
        Assert.That(AutonomousStableCandidateStore.EntryMatches(entry, _ => "DOORFP"), Is.True);
    }
}
