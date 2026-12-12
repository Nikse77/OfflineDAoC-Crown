using System.IO;
using System.Text;
using NUnit.Framework;

namespace OfflineDaoc.ArmorSets.Tests;

/// <summary>Owner 2026-12-12: the install and the restore, on a made-up client folder in a temporary directory.</summary>
public class InstallerTests
{
    private string _runtime = "";
    private string Client => Path.Combine(_runtime, "client-opendaoc");

    [SetUp]
    public void MakeClient()
    {
        _runtime = Path.Combine(Path.GetTempPath(), "armorset-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(Client, "app", "figures", "Mskins"));
        Directory.CreateDirectory(Path.Combine(Client, "tools", "skins"));
        Directory.CreateDirectory(Path.Combine(_runtime, "data"));
        File.WriteAllBytes(Path.Combine(Client, "app", "gamedata.mpk"), [1, 1]);
        File.WriteAllBytes(Path.Combine(Client, "app", "figures", "Mskins", "mskin097.mpk"), [9, 7]);
        File.WriteAllBytes(Path.Combine(Client, "tools", "skins", "cata_old_x.png"), [5]);
        File.WriteAllText(Path.Combine(Client, "client-sync-files.txt"), "# Client files\r\napp/gamedata.mpk\r\ntools/skins/cata_old_x.png\r\n");
        File.WriteAllText(Path.Combine(Client, "tools", "CHECKSUMS.txt"), $"{new string('0', 64)}  tools/skins/cata_old_x.png\r\n");
    }

    [TearDown]
    public void RemoveClient()
    {
        if (Directory.Exists(_runtime)) Directory.Delete(_runtime, recursive: true);
    }

    private ArmorInstaller Installer(bool gameRunning = false, int second = 0) =>
        new(Client, () => gameRunning, () => new DateTime(2026, 12, 12, 10, 0, second));

    private static InstallRequest Request() => new("Dragon Plate",
        [("gamedata.mpk", [2, 2]), ("figures/Mskins/mskin097.mpk", [8, 8])],
        [("cata_old_x.png", [6]), ("cata_new_y.png", [7])],
        "id;name;category\n4897;Dragon Plate Breast;torso\n");

    [Test]
    public void AnInstallWritesEveryFileAndKeepsABackupOfWhatItReplaced()
    {
        string backup = Installer().Install(Request());
        Assert.Multiple(() =>
        {
            Assert.That(Path.GetFileName(backup), Is.EqualTo("client-opendaoc-backup-armorset-dragon-plate-20261212-100000"));
            Assert.That(File.ReadAllBytes(Path.Combine(Client, "app", "gamedata.mpk")), Is.EqualTo(new byte[] { 2, 2 }));
            Assert.That(File.ReadAllBytes(Path.Combine(Client, "app", "figures", "Mskins", "mskin097.mpk")), Is.EqualTo(new byte[] { 8, 8 }));
            Assert.That(File.ReadAllBytes(Path.Combine(Client, "tools", "skins", "cata_new_y.png")), Is.EqualTo(new byte[] { 7 }));
            Assert.That(File.ReadAllText(Path.Combine(_runtime, "data", "armor_set_looks.csv")), Does.Contain("4897;Dragon Plate Breast;torso"));
            Assert.That(File.ReadAllText(Path.Combine(Client, "client-sync-files.txt")),
                Is.EqualTo("# Client files\r\napp/gamedata.mpk\r\ntools/skins/cata_old_x.png\r\ntools/skins/cata_new_y.png\r\n"));
            string checksums = File.ReadAllText(Path.Combine(Client, "tools", "CHECKSUMS.txt"));
            Assert.That(checksums.Split("\r\n", StringSplitOptions.RemoveEmptyEntries), Has.Length.EqualTo(2), "one line per file");
            Assert.That(checksums, Does.Not.Contain(new string('0', 64)), "the replaced painting's hash is updated");
            Assert.That(File.ReadAllBytes(Path.Combine(backup, "app", "gamedata.mpk")), Is.EqualTo(new byte[] { 1, 1 }));
            Assert.That(File.ReadAllBytes(Path.Combine(backup, "tools", "skins", "cata_old_x.png")), Is.EqualTo(new byte[] { 5 }));
            Assert.That(File.Exists(Path.Combine(backup, "RESTORE.txt")), Is.True);
            Assert.That(Directory.GetFiles(Client, "*.armorset-tmp", SearchOption.AllDirectories), Is.Empty, "no temporary file left");
        });
    }

    [Test]
    public void ARestorePutsEveryFileBackAndRemovesTheNewOnes()
    {
        ArmorInstaller installer = Installer();
        string syncBefore = File.ReadAllText(Path.Combine(Client, "client-sync-files.txt"));
        string backup = installer.Install(Request());
        Assert.That(installer.Backups(), Is.EqualTo(new[] { backup }));

        installer.Restore(backup);
        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllBytes(Path.Combine(Client, "app", "gamedata.mpk")), Is.EqualTo(new byte[] { 1, 1 }));
            Assert.That(File.ReadAllBytes(Path.Combine(Client, "app", "figures", "Mskins", "mskin097.mpk")), Is.EqualTo(new byte[] { 9, 7 }));
            Assert.That(File.ReadAllBytes(Path.Combine(Client, "tools", "skins", "cata_old_x.png")), Is.EqualTo(new byte[] { 5 }));
            Assert.That(File.Exists(Path.Combine(Client, "tools", "skins", "cata_new_y.png")), Is.False, "new painting removed");
            Assert.That(File.Exists(Path.Combine(_runtime, "data", "armor_set_looks.csv")), Is.False, "the looks file did not exist before");
            Assert.That(File.ReadAllText(Path.Combine(Client, "client-sync-files.txt")), Is.EqualTo(syncBefore));
        });
    }

    [Test]
    public void NothingIsWrittenWhileTheGameRuns()
    {
        Assert.Throws<InvalidOperationException>(() => Installer(gameRunning: true).Install(Request()));
        Assert.That(File.ReadAllBytes(Path.Combine(Client, "app", "gamedata.mpk")), Is.EqualTo(new byte[] { 1, 1 }));
        Assert.That(Installer().Backups(), Is.Empty);
    }

    [Test]
    public void TheSyncListGetsAPathOnlyOnce()
    {
        byte[] list = Encoding.UTF8.GetBytes("a\r\nTools/Skins/X.png\r\n");
        Assert.That(Encoding.UTF8.GetString(ArmorInstaller.UpdatedSyncList(list, ["tools/skins/x.png", "tools/skins/y.png", "tools/skins/y.png"])),
            Is.EqualTo("a\r\nTools/Skins/X.png\r\ntools/skins/y.png\r\n"));
        Assert.That(Encoding.UTF8.GetString(ArmorInstaller.UpdatedSyncList(Encoding.UTF8.GetBytes("a"), ["b"])), Is.EqualTo("a\r\nb\r\n"));
    }

    [Test]
    public void TheChecksumOfAFileIsItsSha256()
    {
        byte[] result = ArmorInstaller.UpdatedChecksums([], [("tools/skins/abc.png", Encoding.ASCII.GetBytes("abc"))]);
        Assert.That(Encoding.UTF8.GetString(result),
            Is.EqualTo("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad  tools/skins/abc.png\r\n"));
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
