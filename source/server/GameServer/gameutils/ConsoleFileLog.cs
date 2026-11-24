#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace OfflineDaoc.ServerChannel
{
    /// <summary>
    /// The server's console, written to a bounded file by the server itself (owner 2026-11-24). The dashboard used to read the server's
    /// redirected standard output into <c>runtime\logs\server-console.log</c>; with the server no longer tied to the dashboard that
    /// output has nowhere to go, so the server keeps the file and the "Server Log" tab reads it whoever started the server.
    /// Segments are rotated (<c>server-console.log.1</c> … <c>.8</c>) and the oldest is removed once the total passes the cap.
    /// Nothing here throws: a line that cannot be written is dropped, because the console must never be able to stop the server.
    /// </summary>
    public sealed class ConsoleFileLog : TextWriter
    {
        public const long DefaultSegmentBytes = 512L * 1024 * 1024;
        public const long DefaultTotalBytes = 2L * 1024 * 1024 * 1024;
        private const int MaximumArchiveFiles = 8;

        private readonly object _sync = new();
        private readonly string _path;
        private readonly long _segmentBytes;
        private readonly long _totalBytes;
        private readonly StringBuilder _line = new();
        private StreamWriter? _writer;
        private long _currentBytes;

        public ConsoleFileLog(string path, long segmentBytes = DefaultSegmentBytes, long totalBytes = DefaultTotalBytes)
        {
            _path = Path.GetFullPath(path);
            _segmentBytes = Math.Max(1024, segmentBytes);
            _totalBytes = Math.Max(_segmentBytes, totalBytes);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            if (File.Exists(_path) && new FileInfo(_path).Length >= _segmentBytes)
                Rotate();
            OpenWriter();
            PruneOldestArchives();
        }

        public override Encoding Encoding => Encoding.UTF8;

        /// <summary>Sends everything the server writes to the console, and to the error output, into the file.</summary>
        public static ConsoleFileLog Redirect(string path)
        {
            var log = new ConsoleFileLog(path);
            Console.SetOut(log);
            Console.SetError(log);
            return log;
        }

        public override void Write(char value)
        {
            lock (_sync)
            {
                if (value == '\n') EndLine();
                else if (value != '\r') _line.Append(value);
            }
        }

        public override void Write(string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            lock (_sync)
            {
                foreach (char c in value) Write(c);
            }
        }

        public override void Write(char[] buffer, int index, int count)
        {
            lock (_sync)
            {
                for (int i = index; i < index + count; i++) Write(buffer[i]);
            }
        }

        public override void WriteLine()
        {
            lock (_sync) EndLine();
        }

        public override void WriteLine(string? value)
        {
            lock (_sync)
            {
                Write(value);
                EndLine();
            }
        }

        public override void Flush()
        {
            lock (_sync)
            {
                try { _writer?.Flush(); }
                catch (IOException) { }
            }
        }

        private void EndLine()
        {
            string text = _line.ToString();
            _line.Clear();
            try
            {
                long bytes = Encoding.UTF8.GetByteCount(text) + Environment.NewLine.Length;
                if (_currentBytes > 0 && _currentBytes + bytes > _segmentBytes)
                    Rotate();
                if (_writer is null)
                    OpenWriter();
                _writer!.WriteLine(text);
                _writer.Flush();
                _currentBytes += bytes;
            }
            catch (IOException) { /* a locked or missing file: this line is dropped, the next one tries again */ }
            catch (UnauthorizedAccessException) { }
        }

        private void OpenWriter()
        {
            var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            _currentBytes = stream.Length;
            _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = false };
        }

        private void Rotate()
        {
            try { _writer?.Dispose(); }
            catch (IOException) { }
            _writer = null;
            try
            {
                string oldest = ArchivePath(MaximumArchiveFiles);
                if (File.Exists(oldest)) File.Delete(oldest);
                for (int index = MaximumArchiveFiles - 1; index >= 1; index--)
                {
                    string source = ArchivePath(index);
                    if (File.Exists(source)) File.Move(source, ArchivePath(index + 1), true);
                }

                if (File.Exists(_path)) File.Move(_path, ArchivePath(1), true);
            }
            catch (IOException) { /* something holds the file: keep appending to the current one */ }
            catch (UnauthorizedAccessException) { }
            finally
            {
                OpenWriter(); // always reopened: a failed rename must not leave the writer closed for good
            }

            PruneOldestArchives();
        }

        private void PruneOldestArchives()
        {
            long total = (_writer != null ? _currentBytes : (File.Exists(_path) ? new FileInfo(_path).Length : 0)) +
                Enumerable.Range(1, MaximumArchiveFiles).Select(ArchivePath).Where(File.Exists).Sum(file => new FileInfo(file).Length);
            for (int index = MaximumArchiveFiles; index >= 1 && total > _totalBytes; index--)
            {
                string archive = ArchivePath(index);
                if (!File.Exists(archive)) continue;
                long length = new FileInfo(archive).Length;
                File.Delete(archive);
                total -= length;
            }
        }

        private string ArchivePath(int index) => $"{_path}.{index}";

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lock (_sync)
                {
                    try { _writer?.Dispose(); }
                    catch (IOException) { }
                    _writer = null;
                }
            }

            base.Dispose(disposing);
        }
    }
}
