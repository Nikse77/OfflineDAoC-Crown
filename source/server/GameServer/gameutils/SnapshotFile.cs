#nullable enable
using System;
using System.IO;
using System.Threading;

namespace OfflineDaoc.ServerChannel
{
    /// <summary>
    /// Replaces a snapshot file the dashboards read (<c>bot-world.json</c>, <c>rvr-world.json</c>) with a freshly written one. A dashboard that
    /// opens the file at that very moment makes the replacement fail with "access denied" for a few milliseconds; with the dashboard no longer
    /// started together with the server (owner 2026-11-24) that happens whenever a dashboard is opened, so the replacement is tried again.
    /// </summary>
    public static class SnapshotFile
    {
        public const int DefaultAttempts = 5;
        public const int DefaultWaitMilliseconds = 40;

        public static void Replace(string temporaryPath, string path, int attempts = DefaultAttempts, int waitMilliseconds = DefaultWaitMilliseconds)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(temporaryPath, path, true);
                    return;
                }
                catch (Exception exception) when (attempt < attempts && exception is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(waitMilliseconds * attempt);
                }
            }
        }
    }
}
