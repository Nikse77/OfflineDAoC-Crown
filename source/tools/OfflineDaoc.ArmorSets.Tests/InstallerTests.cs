using System.IO;
using NUnit.Framework;

namespace OfflineDaoc.ArmorSets.Tests;

/// <summary>Owner 2026-12-12: the install and the restore, on a made-up client folder in a temporary directory.</summary>
public class InstallerTests
{
    private string _runtime = "";
    private string Client => Path.Combine(_runtime, "client-opendaoc");
    private string Sets => Path.Combine(Client, "crown-client", "sets");
    private string Looks => Path.Combine(_runtime, "data", "armor_set_looks.csv");

    [SetUp]
    public void MakeClient()
    {
        _runtime = Path.Combine(Path.GetTempPath(), "armorset-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(Client, "app"));
        Directory.CreateDirectory(Sets);
        File.WriteAllBytes(Path.Combine(Client, "app", "gamedata.mpk"), [1, 1]);
        File.WriteAllBytes(Path.Combine(Sets, "sets.csv"), [9, 7]);
        File.WriteAllBytes(Path.Combine(Sets, "cata_old_x.dds"), [5]);
    }

    [TearDown]
    public void RemoveClient()
    {
        if (Directory.Exists(_runtime)) Directory.Delete(_runtime, recursive: true);
    }

    private ArmorInstaller Installer() => new(Client, () => new DateTime(2026, 12, 12, 10, 0, 0));

    private static InstallRequest Request() => new("Dragon Plate",
        [("cata_old_x.dds", [6]), ("cata_new_y.dds", [7]), ("sets.csv", [8, 8])],
        [("cata_new_y.png", [4])],
        "id;name;category\n4897;Dragon Plate Breast;torso\n");

    [Test]
    public void AnInstallWritesTheSetsThePaintingsAndTheReskinFileAndKeepsABackup()
    {
        ArmorInstaller installer = Installer();
        string[] before = Directory.GetFiles(Path.Combine(Client, "app"), "*", SearchOption.AllDirectories);
        string backup = installer.Install(Request());
        Assert.Multiple(() =>
        {
            Assert.That(backup, Is.EqualTo(Path.Combine(_runtime, "armor-sets", "backups", "dragon-plate-20261212-100000")));
            Assert.That(File.ReadAllBytes(Path.Combine(Sets, "sets.csv")), Is.EqualTo(new byte[] { 8, 8 }));
            Assert.That(File.ReadAllBytes(Path.Combine(Sets, "cata_old_x.dds")), Is.EqualTo(new byte[] { 6 }));
            Assert.That(File.ReadAllBytes(Path.Combine(Sets, "cata_new_y.dds")), Is.EqualTo(new byte[] { 7 }));
            Assert.That(File.ReadAllBytes(Path.Combine(installer.PaintingsFolder, "cata_new_y.png")), Is.EqualTo(new byte[] { 4 }));
            Assert.That(File.ReadAllText(Looks), Does.Contain("4897;Dragon Plate Breast;torso"));
            Assert.That(File.ReadAllBytes(Path.Combine(backup, "sets", "sets.csv")), Is.EqualTo(new byte[] { 9, 7 }));
            Assert.That(File.ReadAllBytes(Path.Combine(backup, "sets", "cata_old_x.dds")), Is.EqualTo(new byte[] { 5 }));
            Assert.That(Directory.GetFiles(_runtime, "*.armorset-tmp", SearchOption.AllDirectories), Is.Empty, "no temporary file left");
            Assert.That(Directory.GetFiles(Path.Combine(Client, "app"), "*", SearchOption.AllDirectories), Is.EqualTo(before), "the original client is not touched");
            Assert.That(File.ReadAllBytes(Path.Combine(Client, "app", "gamedata.mpk")), Is.EqualTo(new byte[] { 1, 1 }));
        });
    }

    [Test]
    public void TheQuestionNamesEveryFileThatIsWritten()
    {
        ArmorInstaller installer = Installer();
        var targets = installer.Targets(Request());
        installer.Install(Request());
        Assert.That(targets, Has.Count.EqualTo(5));
        Assert.That(targets.All(File.Exists), Is.True);
    }

    [Test]
    public void ARestorePutsEveryFileBackAndRemovesTheNewOnes()
    {
        ArmorInstaller installer = Installer();
        string backup = installer.Install(Request());
        Assert.That(installer.Backups(), Is.EqualTo(new[] { backup }));

        installer.Restore(backup);
        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllBytes(Path.Combine(Sets, "sets.csv")), Is.EqualTo(new byte[] { 9, 7 }));
            Assert.That(File.ReadAllBytes(Path.Combine(Sets, "cata_old_x.dds")), Is.EqualTo(new byte[] { 5 }));
            Assert.That(File.Exists(Path.Combine(Sets, "cata_new_y.dds")), Is.False, "new texture removed");
            Assert.That(File.Exists(Path.Combine(installer.PaintingsFolder, "cata_new_y.png")), Is.False, "new painting removed");
            Assert.That(File.Exists(Looks), Is.False, "the looks file did not exist before");
        });
    }

    [TestCase("Dragon Plate", "dragon-plate")]
    [TestCase("King's Guard", "king-s-guard")]
    [TestCase("!!!", "set")]
    public void TheBackupFolderNamesTheSet(string label, string slug) => Assert.That(ArmorInstaller.Slug(label), Is.EqualTo(slug));

    [TestCase("Breast", "torso")]
    [TestCase("Legs", "legs")]
    [TestCase("Arms", "arms")]
    [TestCase("Gloves", "hands")]
    [TestCase("Boots", "feet")]
    [TestCase("Helm", null)]
    public void EachPieceGoesToItsReskinCategory(string slot, string? category) => Assert.That(OwnerLooks.CategoryOf(slot), Is.EqualTo(category));
}
