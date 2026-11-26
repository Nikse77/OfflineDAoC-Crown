using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop.Web;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-26: the game client sync list (client-sync-files.txt). The server builds a separate manifest from the paths in that
    /// file, relative to client-opendaoc; comments, blank lines, Windows separators and directories are accepted, unsafe paths and missing
    /// files stop the manifest, and the list file itself is never synchronized.
    /// </summary>
    [TestFixture]
    public class UT_GameClientUpdate
    {
        private string _root = string.Empty;
        private string _list = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "game-client-sync-" + Guid.NewGuid().ToString("N"));
            _list = Path.Combine(_root, GameClientManifest.ListFileName);
            Write("app/game.dll", "game");
            Write("app/pregame/character_creation.xml", "<creation />");
            Write("app/pregame/splash.mpk", "splash");
            Write("tools/read.me", "read me");
            WriteList("app/game.dll", "app/pregame/splash.mpk", "tools/read.me");
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_root, true);

        private void Write(string relative, string text)
        {
            string path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        private void WriteList(params string[] lines) => File.WriteAllText(_list, string.Join("\n", lines));

        private GameClientManifestDto Build() => GameClientManifest.Build(_root, _list);

        private static string[] Paths(GameClientManifestDto manifest) =>
            manifest.Files.Select(file => file.Path).OrderBy(path => path, StringComparer.Ordinal).ToArray();

        [Test]
        public void TheListBuildsAManifestRelativeToTheClientFolder()
        {
            GameClientManifestDto manifest = Build();

            Assert.That(Paths(manifest), Is.EqualTo(new[] { "app/game.dll", "app/pregame/splash.mpk", "tools/read.me" }));
            ClientManifestFile game = manifest.Files.Single(file => file.Path == "app/game.dll");
            Assert.That(game.Size, Is.EqualTo(new FileInfo(Path.Combine(_root, "app", "game.dll")).Length));
            Assert.That(game.Sha256, Is.EqualTo(ClientUpdate.HashOf(Path.Combine(_root, "app", "game.dll"))));
            Assert.That(manifest.Files.All(file => !file.Path.Contains('\\')), Is.True, "the manifest always uses forward slashes");
        }

        [Test]
        public void CommentsBlankLinesDuplicatesAndWindowsSeparatorsAreAccepted()
        {
            WriteList("# kept in sync", "", "app/game.dll", "app\\game.dll", "tools/read.me");

            Assert.That(Paths(Build()), Is.EqualTo(new[] { "app/game.dll", "tools/read.me" }));
        }

        [Test]
        public void ADirectoryEntryIncludesItsFilesRecursively()
        {
            WriteList("app/pregame/");

            Assert.That(Paths(Build()), Is.EqualTo(new[] { "app/pregame/character_creation.xml", "app/pregame/splash.mpk" }));
        }

        [Test]
        public void AListedFileThatDoesNotExistStopsTheManifest()
        {
            WriteList("app/missing.dll");

            Assert.Throws<InvalidDataException>(() => Build());
        }

        [TestCase("../outside.txt")]
        [TestCase("app/../../outside.txt")]
        [TestCase("/rooted.txt")]
        [TestCase("C:/windows/file.txt")]
        [TestCase("./app/game.dll")]
        public void APathOutsideTheClientFolderIsRefused(string path)
        {
            WriteList(path);

            Assert.Throws<InvalidDataException>(() => Build());
        }

        [Test]
        public void TheListFileItselfIsNeverSynchronized()
        {
            WriteList("client-sync-files.txt", "app/game.dll");

            Assert.That(Paths(Build()), Is.EqualTo(new[] { "app/game.dll" }));
            Assert.That(GameClientManifest.IsListed(_root, _list, "client-sync-files.txt"), Is.False);
        }

        [Test]
        public void TheVersionChangesWhenAListedFileChanges()
        {
            string before = Build().Version;
            Write("app/game.dll", "a different game");
            File.SetLastWriteTimeUtc(Path.Combine(_root, "app", "game.dll"), DateTime.UtcNow.AddMinutes(5));

            Assert.That(Build().Version, Is.Not.EqualTo(before));
        }

        [Test]
        public void TheVersionChangesWhenTheListChanges()
        {
            string before = Build().Version;
            Write("app/pregame/character_creation.xml", "changed");
            WriteList("app/game.dll", "app/pregame/splash.mpk", "app/pregame/character_creation.xml");

            Assert.That(Build().Version, Is.Not.EqualTo(before));
        }

        [Test]
        public void TheVersionIsStableWhenNothingChanges()
        {
            Assert.That(Build().Version, Is.EqualTo(Build().Version));
        }

        [Test]
        public void IsListedAnswersForExactFilesAndDirectoryEntries()
        {
            WriteList("app/game.dll", "tools/");

            Assert.That(GameClientManifest.IsListed(_root, _list, "app/game.dll"), Is.True);
            Assert.That(GameClientManifest.IsListed(_root, _list, "tools/read.me"), Is.True);
            Assert.That(GameClientManifest.IsListed(_root, _list, "app/pregame/splash.mpk"), Is.False);
            Assert.That(GameClientManifest.IsListed(_root, _list, "../outside.txt"), Is.False);
            Assert.That(GameClientManifest.IsListed(_root, _list, null), Is.False);
        }

        [Test]
        public void AnEmptyListIsRefused()
        {
            WriteList("# nothing here", "");

            Assert.Throws<InvalidDataException>(() => Build());
        }

        [Test]
        public void TheManifestSortsItsFiles()
        {
            WriteList("tools/read.me", "app/game.dll", "app/pregame/splash.mpk");

            Assert.That(Build().Files.Select(file => file.Path), Is.Ordered);
        }
    }
}
