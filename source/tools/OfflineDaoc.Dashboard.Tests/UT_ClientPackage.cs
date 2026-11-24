using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop.Web;

namespace DOL.UnitTests
{
    /// <summary>The zip of the client-only program that the web dashboard offers (owner 2026-11-18).</summary>
    [TestFixture]
    public class UT_ClientPackage
    {
        private string _folder = string.Empty;

        [SetUp] public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "client-package-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_folder, "sub", "deeper"));
            File.WriteAllText(Path.Combine(_folder, "client.exe"), "program");
            File.WriteAllText(Path.Combine(_folder, "sub", "library.dll"), "library");
            File.WriteAllText(Path.Combine(_folder, "sub", "deeper", "data.json"), "{}");
        }

        [TearDown] public void TearDown() => Directory.Delete(_folder, true);

        private byte[] Zip(string? address)
        {
            using var output = new MemoryStream();
            ClientPackage.Write(output, _folder, address);
            return output.ToArray();
        }

        private static string[] Names(byte[] zip)
        {
            using var archive = new ZipArchive(new MemoryStream(zip));
            return archive.Entries.Select(entry => entry.FullName).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        }

        [Test] public void EveryFileOfTheFolderIsUnderTheDashboardFolderOfTheZip()
        {
            Assert.That(Names(Zip(null)), Is.EqualTo(new[] { "CREATE DESKTOP SHORTCUT.cmd", "START CLIENT ONLY.cmd", "dashboard/client.exe", "dashboard/sub/deeper/data.json", "dashboard/sub/library.dll" }));
        }

        [Test] public void TheLauncherIsNextToTheDashboardFolderAndStartsTheProgramInIt()
        {
            using var archive = new ZipArchive(new MemoryStream(Zip(null)));
            using var reader = new StreamReader(archive.GetEntry("START CLIENT ONLY.cmd")!.Open());
            string script = reader.ReadToEnd();
            Assert.That(script, Does.Contain("start \"\" \"%~dp0dashboard\\OfflineDaoc.Dashboard.Desktop.Client.exe\""));
            Assert.That(script, Does.Contain("if not exist \"%~dp0dashboard\\OfflineDaoc.Dashboard.Desktop.Client.exe\""));
            Assert.That(script.Replace("\r\n", "").Contains('\n'), Is.False, "Windows line ends only");
        }

        [Test] public void TheShortcutScriptTargetsTheProgramWithItsOwnIconOnTheDesktop()
        {
            using var archive = new ZipArchive(new MemoryStream(Zip(null)));
            using var reader = new StreamReader(archive.GetEntry("CREATE DESKTOP SHORTCUT.cmd")!.Open());
            string script = reader.ReadToEnd();
            Assert.That(script, Does.Contain("set \"TARGET=%~dp0dashboard\\OfflineDaoc.Dashboard.Desktop.Client.exe\""));
            Assert.That(script, Does.Contain("CreateShortcut"));
            Assert.That(script, Does.Contain("GetFolderPath('Desktop')"));
            Assert.That(script, Does.Contain("IconLocation = $env:TARGET + ',0'"));
            Assert.That(script.Replace("\r\n", "").Contains('\n'), Is.False, "Windows line ends only");
            Assert.That(script, Does.Not.Contain("{"), "an interpolation that was not replaced");
        }

        [Test] public void TheFilesKeepTheirContent()
        {
            using var archive = new ZipArchive(new MemoryStream(Zip(null)));
            using var reader = new StreamReader(archive.GetEntry("dashboard/sub/library.dll")!.Open());
            Assert.That(reader.ReadToEnd(), Is.EqualTo("library"));
        }

        [Test] public void TheServerAddressIsNextToTheDashboardFolderWhenThereIsOne()
        {
            byte[] zip = Zip("192.168.1.68");
            Assert.That(Names(zip), Does.Contain("server-address.txt"));
            using var archive = new ZipArchive(new MemoryStream(zip));
            using var reader = new StreamReader(archive.GetEntry("server-address.txt")!.Open());
            Assert.That(reader.ReadToEnd().Trim(), Is.EqualTo("192.168.1.68"));
        }

        [TestCase(null)] [TestCase("")] [TestCase("   ")]
        public void WithoutAnAddressThereIsNoAddressFile(string? address) => Assert.That(Names(Zip(address)), Does.Not.Contain("server-address.txt"));

        [TestCase("192.168.1.68", "192.168.1.68")] [TestCase("chuwi", "chuwi")] [TestCase("chuwi.local", "chuwi.local")]
        [TestCase("localhost", null)] [TestCase("LOCALHOST", null)] [TestCase("127.0.0.1", null)] [TestCase("", null)]
        public void OnlyAnAddressOfAnotherComputerGoesToTheClient(string host, string? expected) =>
            Assert.That(ClientPackage.AddressForClient(host), Is.EqualTo(expected));
    }
}
