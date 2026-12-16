using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-16: permanent unreachable-service skips, keyed by service identity and NPC position.</summary>
[TestFixture]
public class UT_UnreachableServiceStore
{
    private sealed class TestNpc : GameNPC
    {
        public string TestId;
        public int TestX, TestY, TestZ;
        public override string InternalID { get => TestId; set => TestId = value; }
        public override int X => TestX;
        public override int Y => TestY;
        public override int Z => TestZ;
    }

    [SetUp]
    public void Prepare()
    {
        AutonomousServiceReachability.Clear();
        AutonomousUnreachableServiceStore.Configure(null);
    }

    [Test]
    public void TheApproachKeyIgnoresPositionButTheSkipKeyIncludesIt()
    {
        var npc = (TestNpc)RuntimeHelpers.GetUninitializedObject(typeof(TestNpc));
        npc.TestId = "npc-1";
        npc.TestX = 100; npc.TestY = 200; npc.TestZ = 300;
        string approachKey = AutonomousServiceReachability.Key(npc);
        string skipKey = AutonomousServiceReachability.SkipKey(npc);
        npc.TestX = 150;
        Assert.That(AutonomousServiceReachability.Key(npc), Is.EqualTo(approachKey),
            "the shared approach-memory key must stay stable");
        Assert.That(AutonomousServiceReachability.SkipKey(npc), Is.Not.EqualTo(skipKey));
    }

    [Test]
    public void ASharedSkipIsPermanentAndASingleBotSkipStillExpires()
    {
        var npc = (TestNpc)RuntimeHelpers.GetUninitializedObject(typeof(TestNpc));
        npc.TestId = "npc-skip";
        Assert.That(AutonomousServiceReachability.ReportFailure(npc, 1, 0), Is.False);
        Assert.That(AutonomousServiceReachability.IsSkipped(npc, 1, 1_000), Is.True);
        Assert.That(AutonomousServiceReachability.IsSkipped(npc, 1, AutonomousServiceReachability.SkipMilliseconds), Is.False,
            "the single-bot skip still expires");
        Assert.That(AutonomousServiceReachability.ReportFailure(npc, 2, 10_000), Is.True);
        Assert.That(AutonomousServiceReachability.IsSkipped(npc, 3, 10_000 + AutonomousServiceReachability.SkipMilliseconds), Is.True,
            "once shared, the skip is permanent");
    }

    [Test]
    public void ZoneZeroIsARealZoneDistinctFromNoZone()
    {
        Assert.That(AutonomousServiceReachability.SharedSkipApplies(null, null, 0, "FP"), Is.True,
            "no zone applies to every zone");
        Assert.That(AutonomousServiceReachability.SharedSkipApplies((ushort)0, "FP", (ushort)0, "FP"), Is.True,
            "zone 0 (Camelot Hills) is a real zone");
        Assert.That(AutonomousServiceReachability.SharedSkipApplies((ushort)0, "FP", (ushort)0, "OTHER"), Is.False);
        Assert.That(AutonomousServiceReachability.SharedSkipApplies((ushort)0, "FP", null, null), Is.False);
        Assert.That(AutonomousServiceReachability.SharedSkipApplies((ushort)0, "FP", (ushort)1, "FP"), Is.False);
    }

    [Test]
    public void SkipEntriesRoundTripThroughTheFileText()
    {
        var entry = new AutonomousUnreachableServiceStore.Entry("npc-1@10,20,30", "Kel", 100, 10, 20, 30, 11, "DOORFP");
        string text = AutonomousUnreachableServiceStore.Serialize("stamp", new[] { entry });
        Assert.That(AutonomousUnreachableServiceStore.TryParse(text, "stamp", out List<AutonomousUnreachableServiceStore.Entry> read), Is.True);
        Assert.That(read, Has.Count.EqualTo(1));
        Assert.That(read[0], Is.EqualTo(entry));
    }

    [Test]
    public void AFileForAnotherNavmeshOrVersionIsIgnored()
    {
        var entry = new AutonomousUnreachableServiceStore.Entry("npc-1@10,20,30", "Kel", 100, 10, 20, 30, 11, "DOORFP");
        string text = AutonomousUnreachableServiceStore.Serialize("stamp", new[] { entry });
        Assert.That(AutonomousUnreachableServiceStore.TryParse(text, "another stamp", out _), Is.False);
        string oldVersion = text.Replace($"\"Version\":{AutonomousUnreachableServiceStore.FileVersion}", "\"Version\":0");
        Assert.That(AutonomousUnreachableServiceStore.TryParse(oldVersion, "stamp", out _), Is.False);
    }

    [Test]
    public void ASkipEntryIsValidOnlyWhileItsZoneDoorFingerprintMatches()
    {
        var entry = new AutonomousUnreachableServiceStore.Entry("npc-2@10,20,30", "Kuz", 100, 10, 20, 30, 11, "DOORFP");
        Assert.That(AutonomousUnreachableServiceStore.EntryMatches(entry, 11, "DOORFP"), Is.True);
        Assert.That(AutonomousUnreachableServiceStore.EntryMatches(entry, 11, "CHANGED"), Is.False);
        Assert.That(AutonomousUnreachableServiceStore.EntryMatches(entry, 12, "DOORFP"), Is.False);
        Assert.That(AutonomousUnreachableServiceStore.EntryMatches(entry, 11, "DOORFP"), Is.True);
    }
}
