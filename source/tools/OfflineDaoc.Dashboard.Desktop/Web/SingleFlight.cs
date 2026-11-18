#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>
/// One reading at a time: a call that arrives while another runs shares its result instead of starting a second one. The refresh of the
/// picture uses it, so several browsers pressing REFRESH together make the server write one snapshot.
/// </summary>
internal sealed class SingleFlight<T>
{
    private readonly object _sync = new();
    private Task<T>? _running;

    public bool IsRunning
    {
        get { lock (_sync) return _running is { IsCompleted: false }; }
    }

    public Task<T> RunAsync(Func<Task<T>> work)
    {
        lock (_sync)
        {
            if (_running is { IsCompleted: false })
                return _running;
            _running = work();
            return _running;
        }
    }
}
