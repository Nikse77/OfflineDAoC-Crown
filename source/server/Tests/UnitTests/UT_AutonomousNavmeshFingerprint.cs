using System;
using System.IO;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-16: one shared fingerprint for the fixed navmesh files, ignoring server-written memories.</summary>
[TestFixture]
public class UT_AutonomousNavmeshFingerprint
{
    private string _directory;

    [SetUp]
    public void Prepare()
    {
        _directory = Path.Combine(Path.GetTempPath(), "navmesh-fingerprint-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "zone001.nav"), "mesh");
        foreach (string name in new[] { "seams.json", "roads.json", "pockets.json", "border-field.json" })
            File.WriteAllText(Path.Combine(_directory, name), "base");
    }

    [TearDown]
    public void Cleanup() => Directory.Delete(_directory, true);

    [Test]
    public void MemoryFilesDoNotChangeTheFingerprint()
    {
        string before = AutonomousNavmeshFingerprint.Compute(_directory);
        Assert.That(before, Is.Not.Null);
        File.WriteAllText(Path.Combine(_directory, AutonomousZoneStepStore.FileName), "steps");
        File.WriteAllText(Path.Combine(_directory, AutonomousReachablePostStore.FileName), "posts");
        File.WriteAllText(Path.Combine(_directory, "future-memory.json"), "memory");
        Assert.That(AutonomousNavmeshFingerprint.Compute(_directory), Is.EqualTo(before));
    }

    [Test]
    public void ANavmeshFileChangeChangesTheFingerprint()
    {
        string before = AutonomousNavmeshFingerprint.Compute(_directory);
        File.WriteAllText(Path.Combine(_directory, "zone001.nav"), "rebuild");
        Assert.That(AutonomousNavmeshFingerprint.Compute(_directory), Is.Not.EqualTo(before));
    }

    [TestCase("seams.json")]
    [TestCase("roads.json")]
    [TestCase("pockets.json")]
    [TestCase("border-field.json")]
    public void EveryBaseJsonFileBelongsToTheFingerprint(string name)
    {
        string before = AutonomousNavmeshFingerprint.Compute(_directory);
        File.WriteAllText(Path.Combine(_directory, name), "changed base");
        Assert.That(AutonomousNavmeshFingerprint.Compute(_directory), Is.Not.EqualTo(before));
    }

    [Test]
    public void ThePostStoreUsesTheSharedFingerprint()
    {
        Assert.That(AutonomousReachablePostStore.DirectoryStamp(_directory),
            Is.EqualTo(AutonomousNavmeshFingerprint.Compute(_directory)));
    }

    [Test]
    public void AMissingFolderHasNoFingerprint() =>
        Assert.That(AutonomousNavmeshFingerprint.Compute(Path.Combine(_directory, "missing")), Is.Null);
}
