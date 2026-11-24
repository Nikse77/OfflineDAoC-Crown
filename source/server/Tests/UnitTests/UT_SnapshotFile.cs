using System;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using OfflineDaoc.ServerChannel;

namespace DOL.UnitTests
{
    /// <summary>Replacing a snapshot file that a dashboard may be reading at that moment (owner 2026-11-24).</summary>
    [TestFixture]
    public class UT_SnapshotFile
    {
        private string _root = string.Empty;

        [SetUp] public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "snapshot-file-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TearDown] public void TearDown() => Directory.Delete(_root, true);

        private (string Temporary, string Target) Files(string oldText, string newText)
        {
            string target = Path.Combine(_root, "world.json");
            string temporary = target + ".tmp";
            File.WriteAllText(target, oldText);
            File.WriteAllText(temporary, newText);
            return (temporary, target);
        }

        [Test] public void TheFreshFileTakesThePlaceOfTheOldOne()
        {
            (string temporary, string target) = Files("old", "new");

            SnapshotFile.Replace(temporary, target);

            Assert.That(File.ReadAllText(target), Is.EqualTo("new"));
            Assert.That(File.Exists(temporary), Is.False);
        }

        [Test] public async Task AReaderThatLetsGoWithinAFewTriesDoesNotMakeTheReplacementFail()
        {
            (string temporary, string target) = Files("old", "new");
            // opened the way the old dashboard read it: nobody may delete or replace the file while this is open
            var reader = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read);
            Task release = Task.Run(async () => { await Task.Delay(120); reader.Dispose(); });

            SnapshotFile.Replace(temporary, target, attempts: 6, waitMilliseconds: 40);
            await release;

            Assert.That(File.ReadAllText(target), Is.EqualTo("new"));
        }

        [Test] public void AReaderThatNeverLetsGoStillFailsAfterTheLastTry()
        {
            (string temporary, string target) = Files("old", "new");
            using var reader = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read);

            Assert.That(() => SnapshotFile.Replace(temporary, target, attempts: 2, waitMilliseconds: 10),
                Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
            Assert.That(File.ReadAllText(target), Is.EqualTo("old"), "the old snapshot is untouched");
        }

        [Test] public void AReaderThatSharesDeletionNeverBlocksTheReplacement()
        {
            (string temporary, string target) = Files("old", "new");
            using var reader = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            SnapshotFile.Replace(temporary, target, attempts: 1, waitMilliseconds: 0);

            Assert.That(File.ReadAllText(target), Is.EqualTo("new"));
        }
    }
}
