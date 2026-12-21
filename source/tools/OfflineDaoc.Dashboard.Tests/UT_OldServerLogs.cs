using System;
using System.IO;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-21: rotated server logs older than the day before yesterday are deleted before each start.</summary>
    [TestFixture]
    public class UT_OldServerLogs
    {
        private static readonly DateTime Today = new(2026, 12, 21, 15, 30, 0);

        [TestCase("server.2026-12-18.0.log", true)]
        [TestCase("warn.2026-12-03.4.log", true)]
        [TestCase("error.2026-12-18.0.log", true)]
        [TestCase("gm-action.2026-11-30.0.log", true)]
        [TestCase("server.2026-12-19.2.log", false)]
        [TestCase("server.2026-12-20.0.log", false)]
        [TestCase("server.2026-12-21.1.log", false)]
        [TestCase("server.log", false)]
        [TestCase("gm-action.log", false)]
        [TestCase("checkbot-last10.txt", false)]
        [TestCase("cheat.2026-12-01.0.log", false)]
        [TestCase("server.2026-13-40.0.log", false)]
        public void OnlyRotatedLogsBeforeTheDayBeforeYesterdayExpire(string name, bool expired)
        {
            Assert.That(OldServerLogs.IsExpired(name, Today), Is.EqualTo(expired));
        }

        [Test]
        public void DeleteRemovesOnlyTheExpiredFiles()
        {
            string directory = Path.Combine(Path.GetTempPath(), "UT_OldServerLogs_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                foreach (string name in new[] { "server.2026-12-10.0.log", "warn.2026-12-18.1.log", "server.2026-12-19.0.log", "server.log", "notes.txt" })
                    File.WriteAllText(Path.Combine(directory, name), "abc");

                (int files, long bytes) = OldServerLogs.Delete(directory, Today);

                Assert.That(files, Is.EqualTo(2));
                Assert.That(bytes, Is.EqualTo(6));
                Assert.That(Directory.GetFiles(directory), Has.Length.EqualTo(3));
                Assert.That(File.Exists(Path.Combine(directory, "server.2026-12-19.0.log")), Is.True);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public void AMissingDirectoryDeletesNothing()
        {
            Assert.That(OldServerLogs.Delete(Path.Combine(Path.GetTempPath(), "UT_OldServerLogs_missing_" + Guid.NewGuid().ToString("N")), Today), Is.EqualTo((0, 0L)));
        }
    }
}
