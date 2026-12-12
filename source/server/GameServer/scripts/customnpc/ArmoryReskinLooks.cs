using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-12: the looks of the Bounty Reskin Master, reloaded on the fly. The embedded list (armory_reskin_looks.csv) is
    /// read once; the owner's armor sets (<see cref="ArmoryReskinCatalog.OwnerLooksFile"/>, written by Armor Set Studio) are read
    /// again whenever the file's time or size changes, so a new set is offered without a restart. A missing file means no owner
    /// looks; a file that cannot be read now (being written) keeps the last good list and is tried again on the next use.
    /// </summary>
    public sealed class ArmoryReskinLooks
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(typeof(ArmoryReskinLooks));

        private readonly object _sync = new();
        private readonly Func<IReadOnlyList<ArmoryReskinCatalog.Choice>> _embedded;
        private readonly string _path;
        private readonly Func<string, (DateTime Time, long Size)?> _stamp;
        private readonly Func<string, IReadOnlyList<string>> _read;
        private IReadOnlyList<ArmoryReskinCatalog.Choice> _embeddedLooks;
        private IReadOnlyList<ArmoryReskinCatalog.Choice> _current;
        private (DateTime Time, long Size)? _loadedStamp;
        private bool _loaded;

        public ArmoryReskinLooks(Func<IReadOnlyList<ArmoryReskinCatalog.Choice>> embedded, string path,
            Func<string, (DateTime Time, long Size)?> stamp = null, Func<string, IReadOnlyList<string>> read = null)
        {
            _embedded = embedded;
            _path = path;
            _stamp = stamp ?? FileStamp;
            _read = read ?? ReadLines;
        }

        /// <summary>How many times the owner's file was read (for the tests).</summary>
        public int Reads { get; private set; }

        public IReadOnlyList<ArmoryReskinCatalog.Choice> Current()
        {
            lock (_sync)
            {
                _embeddedLooks ??= _embedded();
                (DateTime Time, long Size)? stamp;
                try { stamp = _stamp(_path); }
                catch (Exception) { stamp = _loadedStamp; }
                if (_loaded && Nullable.Equals(stamp, _loadedStamp))
                    return _current;
                if (stamp == null)
                {
                    _current = _embeddedLooks;
                    _loadedStamp = null;
                    _loaded = true;
                    return _current;
                }
                try
                {
                    Reads++;
                    var owner = ArmoryReskinCatalog.Parse(_read(_path));
                    _current = ArmoryReskinCatalog.Merge(_embeddedLooks, owner);
                    _loadedStamp = stamp;
                    _loaded = true;
                    if (log.IsInfoEnabled)
                        log.Info($"ARMORY_RESKIN_OWNER_LOOKS path=\"{_path}\" rows={owner.Count} offered={_current.Count - _embeddedLooks.Count}");
                }
                catch (Exception exception)
                {
                    // Not marked as loaded at this stamp: the next use tries again. Until then the last good list stays.
                    _current ??= _embeddedLooks;
                    if (log.IsWarnEnabled)
                        log.Warn($"ARMORY_RESKIN_OWNER_LOOKS_UNREADABLE path=\"{_path}\" reason=\"{exception.Message}\"");
                }
                return _current;
            }
        }

        private static (DateTime Time, long Size)? FileStamp(string path)
        {
            var info = new FileInfo(path);
            return info.Exists ? (info.LastWriteTimeUtc, info.Length) : null;
        }

        private static IReadOnlyList<string> ReadLines(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, new UTF8Encoding(false));
            var lines = new List<string>();
            while (reader.ReadLine() is { } line)
                lines.Add(line);
            return lines;
        }
    }
}
