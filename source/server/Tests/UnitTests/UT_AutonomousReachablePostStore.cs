using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_AutonomousReachablePostStore
{
    private static readonly AutonomousReachablePostStore.Entry[] Posts =
    [
        new(1, 11, 1, 9154, 7480, 585796.5f, 478103f, 2601f),
        new(100, 111, 2, 11970, 10441, 766117f, 668265f, 5737f),
    ];

    private string _directory;
    private int _savedDelay;

    [SetUp]
    public void Prepare()
    {
        _directory = Path.Combine(Path.GetTempPath(), "muster-post-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _savedDelay = AutonomousReachablePostStore.SaveDelayMilliseconds;
    }

    [TearDown]
    public void Cleanup()
    {
        AutonomousReachablePostStore.Configure(null);
        AutonomousReachablePostStore.SaveDelayMilliseconds = _savedDelay;
        Directory.Delete(_directory, true);
    }

    [Test]
    public void PostsRoundTripThroughTheFileText()
    {
        string text = AutonomousReachablePostStore.Serialize("stamp", Posts);
        Assert.That(AutonomousReachablePostStore.TryParse(text, "stamp", out List<AutonomousReachablePostStore.Entry> read), Is.True);
        Assert.That(read, Is.EqualTo(Posts));
    }

    [Test]
    public void AFileForAnotherNavmeshOrAlgorithmVersionIsIgnored()
    {
        string text = AutonomousReachablePostStore.Serialize("stamp", Posts);
        Assert.That(AutonomousReachablePostStore.TryParse(text, "another stamp", out var other), Is.False, "another navmesh");
        Assert.That(other, Is.Empty);
        string oldVersion = text.Replace($"\"Version\":{AutonomousReachablePostStore.AlgorithmVersion}", "\"Version\":0");
        Assert.That(oldVersion, Is.Not.EqualTo(text));
        Assert.That(AutonomousReachablePostStore.TryParse(oldVersion, "stamp", out _), Is.False, "another algorithm version");
    }

    [TestCase("")]
    [TestCase("not json")]
    [TestCase("{}")]
    [TestCase("{\"Version\":1,\"Stamp\":\"stamp\",\"Posts\":[[1,2,3]]}")]
    [TestCase("{\"Version\":1,\"Stamp\":\"stamp\",\"Posts\":[[70000,2,3,4,5,6,7,8]]}")]
    [TestCase("{\"Version\":1,\"Stamp\":\"stamp\",\"Posts\":[null]}")]
    public void ADamagedFileIsIgnoredNotTrusted(string text) =>
        Assert.That(AutonomousReachablePostStore.TryParse(text, "stamp", out _), Is.False);

    [Test]
    public void TheStampChangesWithAnyFileAndNotWithTheOrder()
    {
        var files = new[] { ("zone001.nav", 100L, 5L), ("zone002.nav", 200L, 6L) };
        string stamp = AutonomousReachablePostStore.Stamp(files);
        Assert.That(AutonomousReachablePostStore.Stamp(Enumerable.Reverse(files)), Is.EqualTo(stamp), "order");
        Assert.That(AutonomousReachablePostStore.Stamp([("zone001.nav", 101L, 5L), ("zone002.nav", 200L, 6L)]), Is.Not.EqualTo(stamp), "length");
        Assert.That(AutonomousReachablePostStore.Stamp([("zone001.nav", 100L, 7L), ("zone002.nav", 200L, 6L)]), Is.Not.EqualTo(stamp), "last write");
        Assert.That(AutonomousReachablePostStore.Stamp(files.Take(1)), Is.Not.EqualTo(stamp), "a file less");
    }

    [Test]
    public void TheDirectoryStampIgnoresTheStoreFileItself()
    {
        File.WriteAllText(Path.Combine(_directory, "zone001.nav"), "mesh");
        string before = AutonomousReachablePostStore.DirectoryStamp(_directory);
        File.WriteAllText(Path.Combine(_directory, AutonomousReachablePostStore.FileName), "posts");
        Assert.That(AutonomousReachablePostStore.DirectoryStamp(_directory), Is.EqualTo(before));
        File.WriteAllText(Path.Combine(_directory, "zone001.nav"), "a different mesh");
        Assert.That(AutonomousReachablePostStore.DirectoryStamp(_directory), Is.Not.EqualTo(before));
    }

    [Test]
    public void NothingIsReadOrWrittenUntilTheStoreIsConfigured()
    {
        AutonomousReachablePostStore.Configure(null);
        AutonomousReachablePostStore.SaveDelayMilliseconds = 10;
        AutonomousReachablePostStore.ScheduleSave(() => Posts);
        Thread.Sleep(200);
        Assert.That(Directory.GetFiles(_directory), Is.Empty);
        Assert.That(AutonomousReachablePostStore.LoadSaved(), Is.Empty);
        AutonomousReachablePostStore.Configure(Path.Combine(_directory, "missing"));
        Assert.That(AutonomousReachablePostStore.LoadSaved(), Is.Empty, "a missing folder turns the store off");
    }

    [Test]
    public void SavedPostsComeBackOnTheNextRunAndNotAfterTheNavmeshChanges()
    {
        string mesh = Path.Combine(_directory, "zone001.nav");
        File.WriteAllText(mesh, "mesh");
        AutonomousReachablePostStore.Configure(_directory);
        AutonomousReachablePostStore.SaveDelayMilliseconds = 10;
        AutonomousReachablePostStore.ScheduleSave(() => Posts);
        string file = Path.Combine(_directory, AutonomousReachablePostStore.FileName);
        for (int wait = 0; wait < 100 && !File.Exists(file); wait++) Thread.Sleep(50);
        Assert.That(File.Exists(file), Is.True, "saved");
        Assert.That(File.Exists(file + ".tmp"), Is.False, "no temporary file is left");

        Assert.That(AutonomousReachablePostStore.LoadSaved(), Is.EqualTo(Posts));

        File.WriteAllText(mesh, "a rebuilt mesh");
        Assert.That(AutonomousReachablePostStore.LoadSaved(), Is.Empty, "a rebuilt navmesh drops the saved posts");
    }
}
