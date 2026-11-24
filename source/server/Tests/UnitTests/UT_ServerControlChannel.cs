using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OfflineDaoc.ServerChannel;

namespace DOL.UnitTests
{
    /// <summary>The control pipe of the server and the console file it writes (owner 2026-11-24): the dashboard is no longer tied to the server.</summary>
    [TestFixture]
    public class UT_ServerControlChannel
    {
        private string _root = string.Empty;

        [SetUp] public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "server-control-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TearDown] public void TearDown() => Directory.Delete(_root, true);

        [Test] public void TheSameFolderHasTheSamePipeWhateverTheWritingOfItsPath()
        {
            string name = ServerControlChannel.PipeNameFor(_root);

            Assert.That(ServerControlChannel.PipeNameFor(_root + Path.DirectorySeparatorChar), Is.EqualTo(name));
            Assert.That(ServerControlChannel.PipeNameFor(_root.ToUpperInvariant()), Is.EqualTo(name));
            Assert.That(ServerControlChannel.PipeNameFor(Path.Combine(_root, "sub", "..")), Is.EqualTo(name));
        }

        [Test] public void TwoFoldersDoNotShareAPipe()
        {
            Assert.That(ServerControlChannel.PipeNameFor(Path.Combine(_root, "a")), Is.Not.EqualTo(ServerControlChannel.PipeNameFor(Path.Combine(_root, "b"))));
        }

        [Test] public async Task AServerAnswersAPing()
        {
            int exits = 0;
            using var listener = new ServerControlChannel.Listener(_root, () => Interlocked.Increment(ref exits));

            string? reply = await ServerControlChannel.TrySendAsync(_root, ServerControlChannel.PingCommand, 5000);

            Assert.That(reply, Is.EqualTo(ServerControlChannel.Alive));
            Assert.That(exits, Is.Zero, "a ping does not stop the server");
        }

        [Test] public async Task AnExitIsAnsweredThenActedOn()
        {
            using var exited = new ManualResetEventSlim(false);
            using var listener = new ServerControlChannel.Listener(_root, () => exited.Set());

            string? reply = await ServerControlChannel.TrySendAsync(_root, ServerControlChannel.ExitCommand, 5000);

            Assert.That(reply, Is.EqualTo(ServerControlChannel.Accepted));
            Assert.That(exited.Wait(5000), Is.True);
        }

        [Test] public async Task AnUnknownCommandIsRefusedAndStopsNothing()
        {
            int exits = 0;
            using var listener = new ServerControlChannel.Listener(_root, () => Interlocked.Increment(ref exits));

            string? reply = await ServerControlChannel.TrySendAsync(_root, "format c:", 5000);

            Assert.That(reply, Is.EqualTo("unknown"));
            Assert.That(exits, Is.Zero);
        }

        [Test] public async Task TheServerKeepsAnsweringAfterAClientIsGone()
        {
            using var listener = new ServerControlChannel.Listener(_root, () => { });

            for (int i = 0; i < 3; i++)
                Assert.That(await ServerControlChannel.TrySendAsync(_root, ServerControlChannel.PingCommand, 5000), Is.EqualTo(ServerControlChannel.Alive));
        }

        [Test] public async Task NoServerMeansNoAnswerAndNoLongWait()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();

            string? reply = await ServerControlChannel.TrySendAsync(_root, ServerControlChannel.PingCommand, 5000);

            Assert.That(reply, Is.Null);
            Assert.That(clock.ElapsedMilliseconds, Is.LessThan(3000), "a missing pipe must not cost the whole timeout");
        }

        [Test] public void TheConsoleFileHoldsEveryLineEvenWhenWrittenInPieces()
        {
            string path = Path.Combine(_root, "logs", "server-console.log");
            using (var log = new ConsoleFileLog(path))
            {
                log.WriteLine("first");
                log.Write("second ");
                log.Write('a');
                log.Write("b\r\n");
                log.Write(new[] { 't', 'h', 'i', 'r', 'd', '\n' }, 0, 6);
                log.WriteLine();
            }

            Assert.That(File.ReadAllLines(path), Is.EqualTo(new[] { "first", "second ab", "third", "" }));
        }

        [Test] public void TheConsoleFileIsReadableWhileTheServerHoldsItOpen()
        {
            string path = Path.Combine(_root, "server-console.log");
            using var log = new ConsoleFileLog(path);
            log.WriteLine("visible at once");

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);

            Assert.That(reader.ReadToEnd().Trim(), Is.EqualTo("visible at once"));
        }

        [Test] public void TheConsoleFileRotatesAndKeepsOnlyTheArchivesThatFitTheCap()
        {
            string path = Path.Combine(_root, "server-console.log");
            using (var log = new ConsoleFileLog(path, segmentBytes: 1024, totalBytes: 4096))
            {
                for (int i = 0; i < 200; i++)
                    log.WriteLine(new string('x', 99) + i.ToString("D3"));
            }

            string[] files = Directory.GetFiles(_root, "server-console.log*");
            long total = files.Sum(file => new FileInfo(file).Length);

            Assert.That(files.Length, Is.GreaterThan(1), "the file was rotated");
            Assert.That(File.Exists(path + ".1"), Is.True);
            Assert.That(total, Is.LessThanOrEqualTo(4096 + 1024), "the oldest segments were removed");
            Assert.That(File.ReadAllLines(path).Last(), Does.EndWith("199"), "the newest lines are in the current file");
        }

        [Test] public void ADeletedConsoleFileDoesNotMakeTheWritingThrowIntoTheServer()
        {
            string path = Path.Combine(_root, "server-console.log");
            using var log = new ConsoleFileLog(path);
            File.Delete(path); // opened with delete sharing: the writer keeps working on the deleted file

            Assert.DoesNotThrow(() => log.WriteLine("still fine"));
        }
    }
}
