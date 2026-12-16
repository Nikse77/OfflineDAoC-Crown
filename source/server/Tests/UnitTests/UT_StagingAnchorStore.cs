using System.Collections.Generic;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-16: staging keep-anchor connectivity persisted per keep, cell and zone door fingerprint.</summary>
[TestFixture]
public class UT_StagingAnchorStore
{
    [SetUp]
    public void Prepare()
    {
        AutonomousStagingAnchorStore.Configure(null);
        AutonomousStagingAnchorStore.Clear();
    }

    private static AutonomousStagingAnchorStore.Key Key(ushort region = 1, int keepX = 585085, int keepY = 477504,
        int keepZ = 2600, int cellX = 10, int cellY = 20) => new(region, keepX, keepY, keepZ, cellX, cellY);

    [Test]
    public void AnchorsRoundTripThroughTheFileText()
    {
        var entry = new AutonomousStagingAnchorStore.Entry(Key(), true, 1, "DOORFP");
        string text = AutonomousStagingAnchorStore.Serialize("stamp", new[] { entry });
        Assert.That(AutonomousStagingAnchorStore.TryParse(text, "stamp", out List<AutonomousStagingAnchorStore.Entry> read), Is.True);
        Assert.That(read, Has.Count.EqualTo(1));
        Assert.That(read[0], Is.EqualTo(entry));
    }

    [Test]
    public void AFileForAnotherNavmeshOrVersionIsIgnored()
    {
        var entry = new AutonomousStagingAnchorStore.Entry(Key(), true, 1, "DOORFP");
        string text = AutonomousStagingAnchorStore.Serialize("stamp", new[] { entry });
        Assert.That(AutonomousStagingAnchorStore.TryParse(text, "another stamp", out _), Is.False);
        string oldVersion = text.Replace($"\"Version\":{AutonomousStagingAnchorStore.FileVersion}", "\"Version\":0");
        Assert.That(AutonomousStagingAnchorStore.TryParse(oldVersion, "stamp", out _), Is.False);
    }

    [Test]
    public void KeyDistinguishesKeepRegionAndCell()
    {
        var key = Key();
        Assert.That(key, Is.Not.EqualTo(key with { Region = 100 }));
        Assert.That(key, Is.Not.EqualTo(key with { KeepX = 1 }));
        Assert.That(key, Is.Not.EqualTo(key with { KeepY = 1 }));
        Assert.That(key, Is.Not.EqualTo(key with { KeepZ = 1 }));
        Assert.That(key, Is.Not.EqualTo(key with { CellX = 11 }));
        Assert.That(key, Is.Not.EqualTo(key with { CellY = 21 }));
    }

    [Test]
    public void AnEntryIsValidOnlyWhileItsZoneDoorFingerprintMatches()
    {
        var entry = new AutonomousStagingAnchorStore.Entry(Key(), false, 1, "DOORFP");
        Assert.That(AutonomousStagingAnchorStore.EntryMatches(entry, 1, "DOORFP"), Is.True);
        Assert.That(AutonomousStagingAnchorStore.EntryMatches(entry, 1, "CHANGED"), Is.False);
        Assert.That(AutonomousStagingAnchorStore.EntryMatches(entry, 2, "DOORFP"), Is.False);
        Assert.That(AutonomousStagingAnchorStore.EntryMatches(entry, 1, "DOORFP"), Is.True);
    }

    [Test]
    public void RememberedAnswerIsIgnoredUntilTheDoorStateMatches()
    {
        var key = Key(region: 1, keepX: 585085, keepY: 477504, keepZ: 2600, cellX: 30, cellY: 40);
        AutonomousStagingAnchorStore.Remember(key, 1, "DOORFP", true);
        Assert.That(AutonomousStagingAnchorStore.TryGet(key, _ => "DOORFP", out bool connected), Is.True);
        Assert.That(connected, Is.True);
        Assert.That(AutonomousStagingAnchorStore.TryGet(key, _ => "CHANGED", out _), Is.False);
        Assert.That(AutonomousStagingAnchorStore.TryGet(key, _ => "DOORFP", out connected), Is.True);
        Assert.That(connected, Is.True);
    }
}
