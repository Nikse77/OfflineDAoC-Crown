using System;
using System.Threading;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// Owner 2026-12-04: one program instance per Windows session. The first copy owns the named
/// mutex; a second copy is refused instead of opening another dashboard or client window.
/// </summary>
internal sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;

    private SingleInstanceGuard(Mutex mutex) => _mutex = mutex;

    /// <summary>Returns the guard when this process created the mutex, or null when another copy owns it.</summary>
    public static SingleInstanceGuard? TryAcquire(string name)
    {
        try
        {
            var mutex = new Mutex(initiallyOwned: true, name, out bool createdNew);
            if (createdNew)
                return new SingleInstanceGuard(mutex);
            mutex.Dispose();
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            // Another copy at a different elevation/integrity level owns it: treat it as running.
            return null;
        }
    }

    public void Dispose()
    {
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Not owned by this thread; process exit releases the handle anyway.
        }

        _mutex.Dispose();
    }
}
