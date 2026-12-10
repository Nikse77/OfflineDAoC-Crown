using System;
using System.Threading;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// Owner 2026-12-10: WPF can hang forever in TextServicesHost.DeactivateThreadManager() ->
/// ITfThreadMgr.Deactivate() during Dispatcher shutdown, after the window is already closed. The
/// process then stays alive with no window and blocks the next installation. This watchdog is armed
/// when the window starts closing and terminates the process if the normal shutdown has not done so
/// after the grace period.
/// </summary>
internal static class ShutdownWatchdog
{
    public static readonly TimeSpan DefaultGracePeriod = TimeSpan.FromSeconds(10);

    private static readonly object Gate = new();
    private static Timer? _timer;

    public static void Arm(TimeSpan? gracePeriod = null, Action? terminate = null)
    {
        TimeSpan due = gracePeriod ?? DefaultGracePeriod;
        Action exit = terminate ?? (static () => Environment.Exit(0));
        lock (Gate)
        {
            _timer?.Dispose();
            _timer = new Timer(_ => exit(), null, due, Timeout.InfiniteTimeSpan);
        }
    }
}
