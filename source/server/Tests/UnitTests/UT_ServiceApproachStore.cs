using System;
using System.Collections.Generic;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-16: shared service approaches keyed by service, NPC, radius, clear sight and calculation method.</summary>
[TestFixture]
public class UT_ServiceApproachStore
{
    private static AutonomousServiceApproachStore.Key Key(string service = "svc", int x = 10, int y = 20, int z = 30,
        int radius = 280, bool clearSight = false,
        AutonomousServiceApproachStore.Method method = AutonomousServiceApproachStore.Method.Normal) =>
        new(service, x, y, z, radius, clearSight, method);

    [SetUp]
    public void Prepare() => AutonomousServiceApproachStore.Configure(null);

    [Test]
    public void ApproachesRoundTripThroughTheFileText()
    {
        var entry = new AutonomousServiceApproachStore.Entry(Key(), 11, "DOORFP", new Vector3(1, 2, 3));
        string text = AutonomousServiceApproachStore.Serialize("stamp", new[] { entry });
        Assert.That(AutonomousServiceApproachStore.TryParse(text, "stamp", out List<AutonomousServiceApproachStore.Entry> read), Is.True);
        Assert.That(read, Has.Count.EqualTo(1));
        Assert.That(read[0].Key, Is.EqualTo(entry.Key));
        Assert.That(read[0].Zone, Is.EqualTo(entry.Zone));
        Assert.That(read[0].DoorFingerprint, Is.EqualTo(entry.DoorFingerprint));
        Assert.That(read[0].Point, Is.EqualTo(entry.Point));
    }

    [Test]
    public void AFileForAnotherNavmeshOrVersionIsIgnored()
    {
        var entry = new AutonomousServiceApproachStore.Entry(Key(), 11, "DOORFP", Vector3.One);
        string text = AutonomousServiceApproachStore.Serialize("stamp", new[] { entry });
        Assert.That(AutonomousServiceApproachStore.TryParse(text, "another stamp", out _), Is.False);
        string oldVersion = text.Replace($"\"Version\":{AutonomousServiceApproachStore.FileVersion}", "\"Version\":0");
        Assert.That(AutonomousServiceApproachStore.TryParse(oldVersion, "stamp", out _), Is.False);
    }

    [Test]
    public void AnEntryIsValidOnlyWhileItsZoneDoorFingerprintMatches()
    {
        var entry = new AutonomousServiceApproachStore.Entry(Key(), 11, "DOORFP", Vector3.One);
        string current = "DOORFP";
        Assert.That(AutonomousServiceApproachStore.EntryMatches(entry, _ => current), Is.True);
        current = "CHANGED";
        Assert.That(AutonomousServiceApproachStore.EntryMatches(entry, _ => current), Is.False);
        current = "DOORFP";
        Assert.That(AutonomousServiceApproachStore.EntryMatches(entry, _ => current), Is.True);
    }

    [Test]
    public void DifferentMethodsDoNotShareTheEntry()
    {
        var normal = Key("method-test");
        var hotspot = normal with { Method = AutonomousServiceApproachStore.Method.JordheimHotspot };
        Assert.That(normal, Is.Not.EqualTo(hotspot));
        AutonomousServiceApproachStore.Remember(normal, 1, "FP", new Vector3(4, 5, 6));
        Assert.That(AutonomousServiceApproachStore.TryGet(normal, _ => "FP", out Vector3 point), Is.True);
        Assert.That(point, Is.EqualTo(new Vector3(4, 5, 6)));
        Assert.That(AutonomousServiceApproachStore.TryGet(hotspot, _ => "FP", out _), Is.False,
            "the hotspot method must not reuse a normal-resolver approach");
    }

    [Test]
    public void EveryKeyFieldDistinguishesTheApproach()
    {
        var key = Key("key-test");
        Assert.That(key, Is.Not.EqualTo(key with { ServiceId = "other" }));
        Assert.That(key, Is.Not.EqualTo(key with { X = 99 }));
        Assert.That(key, Is.Not.EqualTo(key with { Y = 99 }));
        Assert.That(key, Is.Not.EqualTo(key with { Z = 99 }));
        Assert.That(key, Is.Not.EqualTo(key with { Radius = 279 }));
        Assert.That(key, Is.Not.EqualTo(key with { ClearSight = true }));
    }

    [Test]
    public void AKnownTrainerPointIsReusedFromSharedMemory()
    {
        var trainerKey = AutonomousServiceApproachStore.TrainerKey("trainer-test", 100, 200, 300);
        Assert.That(trainerKey.Radius, Is.EqualTo(280));
        Assert.That(trainerKey.ClearSight, Is.False);
        Assert.That(trainerKey.Method, Is.EqualTo(AutonomousServiceApproachStore.Method.Normal));
        AutonomousServiceApproachStore.Remember(trainerKey, 1, "FP", new Vector3(7, 8, 9));
        Assert.That(AutonomousServiceApproachStore.TryGet(trainerKey, _ => "FP", out Vector3 point), Is.True);
        Assert.That(point, Is.EqualTo(new Vector3(7, 8, 9)));
    }
}
