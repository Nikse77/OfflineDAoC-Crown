using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop.Web;

namespace DOL.UnitTests
{
    /// <summary>The self-update of the client-only program (owner 2026-11-24): manifest, plan, staging, backup and the apply script.</summary>
    [TestFixture]
    public class UT_ClientUpdate
    {
        private string _root = string.Empty;
        private string _server = string.Empty;
        private string _client = string.Empty;

        [SetUp] public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "client-update-" + Guid.NewGuid().ToString("N"));
            _server = Path.Combine(_root, "server");
            _client = Path.Combine(_root, "dashboard");
            Write(_server, "program.exe", "new program");
            Write(_server, "sub/library.dll", "library");
            Write(_server, "sub/deeper/data.json", "{}");
            Write(_client, "program.exe", "old program");
            Write(_client, "sub/library.dll", "library");
            Write(_client, "sub/deeper/data.json", "{}");
        }

        [TearDown] public void TearDown() => Directory.Delete(_root, true);

        private static void Write(string folder, string relative, string text)
        {
            string path = Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        private static string[] Paths(IEnumerable<ClientManifestFile> files) => files.Select(file => file.Path).OrderBy(path => path, StringComparer.Ordinal).ToArray();

        [Test] public void TheManifestListsEveryFileWithForwardSlashesSizeAndHash()
        {
            ClientManifestDto manifest = ClientManifest.Build(_server);

            Assert.That(Paths(manifest.Files), Is.EqualTo(new[] { "program.exe", "sub/deeper/data.json", "sub/library.dll" }));
            ClientManifestFile program = manifest.Files.Single(file => file.Path == "program.exe");
            Assert.That(program.Size, Is.EqualTo(new FileInfo(Path.Combine(_server, "program.exe")).Length));
            Assert.That(program.Sha256, Is.EqualTo(ClientUpdate.HashOf(Path.Combine(_server, "program.exe"))));
        }

        [Test] public void TheManifestFollowsAFileThatChangesAfterTheHashWasCached()
        {
            string before = ClientManifest.Build(_server).Files.Single(file => file.Path == "program.exe").Sha256;
            Write(_server, "program.exe", "a different program");
            File.SetLastWriteTimeUtc(Path.Combine(_server, "program.exe"), DateTime.UtcNow.AddMinutes(5));

            string after = ClientManifest.Build(_server).Files.Single(file => file.Path == "program.exe").Sha256;

            Assert.That(after, Is.Not.EqualTo(before));
        }

        [Test] public void NothingIsFetchedWhenTheVersionIsTheSame()
        {
            var manifest = new ClientManifestDto("0.1.3+abc", ClientManifest.Build(_server).Files);

            Assert.That(ClientUpdate.Plan(_client, manifest, "0.1.3+abc"), Is.Empty);
        }

        [Test] public void TheUpdateButtonChecksEveryFileEvenWhenTheVersionIsTheSame()
        {
            File.Delete(Path.Combine(_client, "sub", "library.dll"));
            Write(_client, "sub/deeper/data.json", "{ damaged }");
            var manifest = new ClientManifestDto("0.1.3+abc", ClientManifest.Build(_server).Files);

            Assert.That(ClientUpdate.Plan(_client, manifest, "0.1.3+abc"), Is.Empty, "the quick check at start trusts the version");
            Assert.That(Paths(ClientUpdate.Plan(_client, manifest, "0.1.3+abc", verifyAll: true)),
                Is.EqualTo(new[] { "program.exe", "sub/deeper/data.json", "sub/library.dll" }));
        }

        [Test] public void TheUpdateButtonFindsNothingWhenEveryFileMatches()
        {
            File.Copy(Path.Combine(_server, "program.exe"), Path.Combine(_client, "program.exe"), true);
            var manifest = new ClientManifestDto("0.1.3+abc", ClientManifest.Build(_server).Files);

            Assert.That(ClientUpdate.Plan(_client, manifest, "0.1.3+abc", verifyAll: true), Is.Empty);
        }

        [Test] public void OnlyTheFilesThatDifferAreFetchedWhenTheVersionIsNot()
        {
            var manifest = new ClientManifestDto("0.1.4+def", ClientManifest.Build(_server).Files);

            Assert.That(Paths(ClientUpdate.Plan(_client, manifest, "0.1.3+abc")), Is.EqualTo(new[] { "program.exe" }));
        }

        [Test] public void AMissingFileIsFetched()
        {
            File.Delete(Path.Combine(_client, "sub", "library.dll"));
            var manifest = new ClientManifestDto("0.1.4+def", ClientManifest.Build(_server).Files);

            Assert.That(Paths(ClientUpdate.Plan(_client, manifest, "0.1.3+abc")), Is.EqualTo(new[] { "program.exe", "sub/library.dll" }));
        }

        [Test] public void AFileOnlyTheClientHasIsLeftAlone()
        {
            Write(_client, "settings-of-this-pc.txt", "mine");
            var manifest = new ClientManifestDto("0.1.4+def", ClientManifest.Build(_server).Files);

            Assert.That(Paths(ClientUpdate.Plan(_client, manifest, "0.1.3+abc")), Does.Not.Contain("settings-of-this-pc.txt"));
        }

        [Test] public void AUnknownLocalVersionChecksEveryFile()
        {
            var manifest = new ClientManifestDto("0.1.4+def", ClientManifest.Build(_server).Files);

            Assert.That(Paths(ClientUpdate.Plan(_client, manifest, null)), Is.EqualTo(new[] { "program.exe" }));
        }

        [TestCase("program.exe", true)]
        [TestCase("sub/deeper/data.json", true)]
        [TestCase("", false)]
        [TestCase(null, false)]
        [TestCase("../outside.txt", false)]
        [TestCase("sub/../../outside.txt", false)]
        [TestCase("/rooted.txt", false)]
        [TestCase("C:/windows/file.txt", false)]
        [TestCase("sub\\library.dll", false)]
        [TestCase("sub//library.dll", false)]
        [TestCase("./program.exe", false)]
        public void OnlyAPathInsideTheProgramFolderIsSafe(string? path, bool expected) =>
            Assert.That(ClientUpdate.IsSafeRelativePath(path), Is.EqualTo(expected));

        private Func<string, CancellationToken, Task<Stream>> ServerFiles(Func<string, string>? alter = null) =>
            (path, _) => Task.FromResult<Stream>(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
                alter?.Invoke(path) ?? File.ReadAllText(Path.Combine(_server, path.Replace('/', Path.DirectorySeparatorChar))))));

        [Test] public async Task StagingDownloadsTheFilesAndChecksThem()
        {
            ClientManifestDto manifest = ClientManifest.Build(_server);
            List<ClientManifestFile> plan = manifest.Files.Where(file => file.Path != "sub/deeper/data.json").ToList();
            string staging = Path.Combine(_root, "staging");
            var steps = new List<int>();

            await ClientUpdate.StageAsync(plan, staging, ServerFiles(), new Progress<(int Done, int Total)>(step => steps.Add(step.Done)), CancellationToken.None);

            Assert.That(File.ReadAllText(Path.Combine(staging, "program.exe")), Is.EqualTo("new program"));
            Assert.That(File.ReadAllText(Path.Combine(staging, "sub", "library.dll")), Is.EqualTo("library"));
            Assert.That(File.Exists(Path.Combine(staging, "sub", "deeper", "data.json")), Is.False);
        }

        [Test] public void AFileThatDoesNotMatchTheManifestStopsTheStaging()
        {
            ClientManifestDto manifest = ClientManifest.Build(_server);
            string staging = Path.Combine(_root, "staging");

            Assert.ThrowsAsync<InvalidDataException>(async () =>
                await ClientUpdate.StageAsync(manifest.Files.ToList(), staging, ServerFiles(path => path == "program.exe" ? "tampered!" : null!), null, CancellationToken.None));
        }

        [Test] public void AnUnsafePathInTheManifestIsNeverStaged()
        {
            var plan = new List<ClientManifestFile> { new("../escape.txt", 1, "00") };

            Assert.ThrowsAsync<InvalidDataException>(async () =>
                await ClientUpdate.StageAsync(plan, Path.Combine(_root, "staging"), ServerFiles(_ => "x"), null, CancellationToken.None));
            Assert.That(File.Exists(Path.Combine(_root, "escape.txt")), Is.False);
        }

        [Test] public void TheBackupHoldsTheCurrentVersionOfEveryFileAboutToBeReplaced()
        {
            ClientManifestDto manifest = ClientManifest.Build(_server);
            File.Delete(Path.Combine(_client, "sub", "library.dll"));
            string backup = Path.Combine(_root, "backup");

            ClientUpdate.Backup(_client, manifest.Files.Where(file => file.Path != "sub/deeper/data.json").ToList(), backup);

            Assert.That(File.ReadAllText(Path.Combine(backup, "program.exe")), Is.EqualTo("old program"));
            Assert.That(File.Exists(Path.Combine(backup, "sub", "library.dll")), Is.False, "a file that did not exist has nothing to restore");
            Assert.That(File.Exists(Path.Combine(backup, "sub", "deeper", "data.json")), Is.False, "a file that is not replaced is not backed up");
        }

        [Test] public void TheApplyScriptWaitsCopiesRestoresAndRestartsTheProgram()
        {
            string script = ClientUpdate.ApplyScript;

            Assert.That(script, Does.Contain("Wait-Process -Id %~1"));
            Assert.That(script.IndexOf("robocopy \"%~2\" \"%~4\"", StringComparison.Ordinal), Is.GreaterThan(script.IndexOf("Wait-Process", StringComparison.Ordinal)));
            Assert.That(script, Does.Contain("if errorlevel 8 goto restore"));
            Assert.That(script, Does.Contain("robocopy \"%~3\" \"%~4\""));
            Assert.That(script, Does.Contain("start \"\" \"%~5\" " + ClientUpdate.UpdatedArgument));
            Assert.That(script, Does.Contain("\r\n"));
        }

        [Test] public void TheWebPortIsTheDashboardsOwn() =>
            Assert.That(ClientUpdate.WebPort, Is.EqualTo(WebPolicy.Port));
    }
}
