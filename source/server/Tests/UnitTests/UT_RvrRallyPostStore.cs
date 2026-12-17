using System;
using System.Collections.Generic;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-16: shared rally posts keyed by keep, armies, realm, slot and orientation, guarded by door fingerprints.</summary>
[TestFixture]
public class UT_RvrRallyPostStore
{
    private static AutonomousRvrRallyPostStore.Key Key(int keep, int slot, int orientation) =>
        new(keep, eRealm.Albion, eRealm.Midgard, eRealm.Albion, slot, orientation);

    [Test]
    public void PostsRoundTripThroughTheFileText()
    {
        var entry = new AutonomousRvrRallyPostStore.Entry(Key(50, 3, 17),
            new Vector3(1, 2, 3),
            new[]
            {
                new AutonomousRvrRallyPostStore.ZonePrint(1, "AAAA"),
                new AutonomousRvrRallyPostStore.ZonePrint(11, "BBBB"),
            });
        string text = AutonomousRvrRallyPostStore.Serialize("stamp", new[] { entry });
        Assert.That(AutonomousRvrRallyPostStore.TryParse(text, "stamp", out List<AutonomousRvrRallyPostStore.Entry> read), Is.True);
        Assert.That(read, Has.Count.EqualTo(1));
        Assert.That(read[0].Key, Is.EqualTo(entry.Key));
        Assert.That(read[0].Point, Is.EqualTo(entry.Point));
        Assert.That(read[0].Zones, Is.EqualTo(entry.Zones));
    }

    [Test]
    public void EveryPostOfTheFileIsReadBack()
    {
        // Owner 2026-12-17: 385 posts were saved and only 3 loaded; posts of different keys crossing the same zones all return.
        var zones = new[] { new AutonomousRvrRallyPostStore.ZonePrint(1, "AAAA") };
        var entries = new AutonomousRvrRallyPostStore.Entry[5];
        for (int slot = 0; slot < entries.Length; slot++)
            entries[slot] = new AutonomousRvrRallyPostStore.Entry(Key(50, slot, 17), new Vector3(slot, slot, slot), zones);
        string text = AutonomousRvrRallyPostStore.Serialize("stamp", entries);
        Assert.That(AutonomousRvrRallyPostStore.TryParse(text, "stamp", out List<AutonomousRvrRallyPostStore.Entry> read), Is.True);
        Assert.That(read, Has.Count.EqualTo(entries.Length));
        for (int slot = 0; slot < entries.Length; slot++)
            Assert.That(read[slot].Key, Is.EqualTo(entries[slot].Key));
    }

    [Test]
    public void AFileForAnotherNavmeshAlgorithmOrVersionIsIgnored()
    {
        var entry = new AutonomousRvrRallyPostStore.Entry(Key(50, 3, 17), Vector3.One,
            new[] { new AutonomousRvrRallyPostStore.ZonePrint(1, "AAAA") });
        string text = AutonomousRvrRallyPostStore.Serialize("stamp", new[] { entry });
        Assert.That(AutonomousRvrRallyPostStore.TryParse(text, "another stamp", out _), Is.False, "another navmesh");
        string oldAlgorithm = text.Replace($"\"PostAlgorithmVersion\":{AutonomousRvrRally.PostAlgorithmVersion}",
            "\"PostAlgorithmVersion\":0");
        Assert.That(AutonomousRvrRallyPostStore.TryParse(oldAlgorithm, "stamp", out _), Is.False, "another post rule");
        string oldVersion = text.Replace($"\"Version\":{AutonomousRvrRallyPostStore.FileVersion}", "\"Version\":0");
        Assert.That(AutonomousRvrRallyPostStore.TryParse(oldVersion, "stamp", out _), Is.False, "another file version");
    }

    [Test]
    public void AnEntryMatchesOnlyItsOwnStoredZones()
    {
        var entry = new AutonomousRvrRallyPostStore.Entry(Key(50, 3, 17), Vector3.One,
            new[] { new AutonomousRvrRallyPostStore.ZonePrint(1, "AAAA") });
        var current = new Dictionary<ushort, string> { [1] = "AAAA", [2] = "OLD" };
        Assert.That(AutonomousRvrRallyPostStore.EntryMatches(entry, id => current[id]), Is.True);
        // A door changed in zone 2, which the route did not cross: the entry stays valid.
        current[2] = "CHANGED";
        Assert.That(AutonomousRvrRallyPostStore.EntryMatches(entry, id => current[id]), Is.True,
            "a zone not stored by the entry does not invalidate it");
        current[1] = "CHANGED";
        Assert.That(AutonomousRvrRallyPostStore.EntryMatches(entry, id => current[id]), Is.False);
        current[1] = "AAAA";
        Assert.That(AutonomousRvrRallyPostStore.EntryMatches(entry, id => current[id]), Is.True,
            "the entry is valid again when the door state returns");
    }

    [Test]
    public void ADifferentOrientationIsADifferentKeyAndDoesNotUseTheEntry()
    {
        var key = Key(keep: 9_999_991, slot: 4, orientation: 0);
        var other = Key(keep: 9_999_991, slot: 4, orientation: 1);
        Assert.That(key, Is.Not.EqualTo(other));
        AutonomousRvrRallyPostStore.Configure(null);
        AutonomousRvrRallyPostStore.Remember(key, new Vector3(7, 8, 9),
            new[] { new AutonomousRvrRallyPostStore.ZonePrint(1, "FP") });
        Assert.That(AutonomousRvrRallyPostStore.TryGet(key, _ => "FP", out Vector3 point), Is.True);
        Assert.That(point, Is.EqualTo(new Vector3(7, 8, 9)));
        Assert.That(AutonomousRvrRallyPostStore.TryGet(other, _ => "FP", out _), Is.False,
            "the same post with another orientation must not be reused");
    }

    [Test]
    public void AtMostThreeDoorStatesAreKeptPerKey()
    {
        var key = Key(keep: 9_999_992, slot: 1, orientation: 2);
        var entries = new List<AutonomousRvrRallyPostStore.Entry>();
        for (int i = 0; i < 4; i++)
            AutonomousRvrRallyPostStore.AddEntry(entries, new AutonomousRvrRallyPostStore.Entry(key, new Vector3(i, 0, 0),
                new[] { new AutonomousRvrRallyPostStore.ZonePrint(1, "FP" + i) }));
        Assert.That(entries.Count, Is.EqualTo(AutonomousRvrRallyPostStore.MaxEntriesPerKey));
        Assert.That(entries.Exists(entry => entry.Zones[0].Fingerprint == "FP0"), Is.False);
        AutonomousRvrRallyPostStore.AddEntry(entries, new AutonomousRvrRallyPostStore.Entry(key, new Vector3(9, 9, 9),
            new[] { new AutonomousRvrRallyPostStore.ZonePrint(1, "FP3") }));
        Assert.That(entries.Count, Is.EqualTo(3), "the same fingerprint replaces its entry");
        Assert.That(entries.Exists(entry => entry.Point == new Vector3(9, 9, 9)), Is.True);
    }

    [TestCase(1, 1, false, false)]
    [TestCase(1, 1, true, true)]
    [TestCase(1, 100, false, true)]
    [TestCase(1, 100, true, true)]
    public void APostIsSharedWhenItsRouteOriginIsFixed(int botRegion, int keepRegion, bool landing, bool shared) =>
        Assert.That(AutonomousRvrRally.CanSharePost((ushort)botRegion, (ushort)keepRegion, landing), Is.EqualTo(shared));
}
