using System.Data.SQLite;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using OfflineDaoc.ServerChannel;
using OfflineDaoc.Launcher;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>What a stop request ended with.</summary>
internal enum StopOutcome
{
    /// <summary>The server is gone.</summary>
    Stopped,
    /// <summary>Nothing was running, or the person declined to force-close a server this program did not start.</summary>
    Nothing,
    /// <summary>The server was asked to exit and is still shutting down; it was not force-closed.</summary>
    StillShuttingDown,
    /// <summary>The server was force-closed and the process has not exited yet.</summary>
    StillRunning,
}

/// <summary>
/// Starts, stops and recognises the game server: the server is the <c>CoreServer.exe</c> of this
/// installation (found by its full path, never by name alone), it is ready when it listens on the game
/// port, it keeps its own console in a bounded rolling log, and it is stopped by sending <c>exit</c> on
/// its control pipe, from this program or from another dashboard (owner 2026-11-24).
/// </summary>
internal sealed class ServerControl
{
    public const int GamePort = 10300;

    /// <summary>The variable that tells the server which file its console is written to (read by <c>CoreServer</c>).</summary>
    public const string ConsoleLogVariable = "OFFLINEDAOC_CONSOLE_LOG";

    private const int ControlTimeoutMilliseconds = 3000;

    private readonly Install _install;
    private Process? _owned;

    public ServerControl(Install install)
    {
        _install = install;
    }

    /// <summary>True from the moment a stop is requested until the process is gone.</summary>
    public bool Stopping { get; private set; }

    /// <summary>Raised on a worker thread when a server started by this program exits.</summary>
    public event Action? Exited;

    public bool IsListening() =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(endpoint => endpoint.Port == GamePort);

    public Process? FindExactProcess()
    {
        foreach (var process in Process.GetProcessesByName("CoreServer"))
        {
            try
            {
                if (string.Equals(process.MainModule?.FileName, _install.ServerExecutable, StringComparison.OrdinalIgnoreCase))
                    return process;
                process.Dispose();
            }
            catch (Exception)
            {
                process.Dispose();
            }
        }

        return null;
    }

    /// <summary>No server of this installation is starting, running or stopping: settings may be edited.</summary>
    public bool IsFullyStopped()
    {
        if (Stopping || _owned is { HasExited: false } || IsListening())
            return false;
        using var process = FindExactProcess();
        return process is null;
    }

    /// <summary>The server is listening, or its process is present (loading the world or shutting down).</summary>
    public bool IsRunningOrPresent()
    {
        if (IsListening()) return true;
        using var process = FindExactProcess();
        return process is not null;
    }

    /// <summary>"Running", "Starting" or "Stopped", with the working set of the process in megabytes.</summary>
    public (string State, bool Listening, double MemoryMb) Probe()
    {
        bool listening = IsListening();
        using var process = FindExactProcess();
        double memory = process is null ? 0d : process.WorkingSet64 / 1024d / 1024d;
        return (listening ? "Running" : process is not null ? "Starting" : "Stopped", listening, memory);
    }

    /// <summary>True while a server started by this program (in this run) is alive. Stopping does not need it: any dashboard can use the control pipe.</summary>
    public bool OwnsRunningServer => _owned is { HasExited: false };

    /// <summary>
    /// Starts the server detached from this program (owner 2026-11-24): no pipe of ours is connected to it, so this window can be closed and
    /// another opened while it runs. The server writes its own console to <see cref="Install.ConsoleLog"/> (it is told where by the
    /// <c>OFFLINEDAOC_CONSOLE_LOG</c> variable) and is stopped through its control pipe, see <see cref="ServerControlChannel"/>.
    /// </summary>
    public void Start()
    {
        Directory.CreateDirectory(_install.LogsDirectory);
        var startInfo = new ProcessStartInfo(_install.ServerExecutable)
        {
            WorkingDirectory = _install.ServerDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.Environment[ConsoleLogVariable] = _install.ConsoleLog;
        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        process.Exited += (_, _) =>
        {
            Stopping = false;
            Exited?.Invoke();
        };
        _owned = process;
        try
        {
            process.Start();
        }
        catch (Exception)
        {
            process.Dispose();
            _owned = null;
            throw;
        }

        // Runtime status is dashboard metadata, not a prerequisite for the server. During startup the
        // server may briefly own SQLite schema and world-load write locks, so a failed status update
        // must never get in the way of the start.
        TryUpdateRuntimeState("Starting", process.Id);
    }

    /// <summary>True when the running server answers on its control pipe, so that it can be asked to exit cleanly (whoever started it).</summary>
    public async Task<bool> CanStopCleanlyAsync() =>
        await ServerControlChannel.TrySendAsync(_install.ServerDirectory, ServerControlChannel.PingCommand, ControlTimeoutMilliseconds) == ServerControlChannel.Alive;

    /// <summary>
    /// Stops the server. A server that answers on its control pipe is asked to exit and given ten seconds. One that does not (a build from
    /// before the pipe, or one still loading the world) is force-closed, but only after <paramref name="confirmForce"/> agrees.
    /// </summary>
    public async Task<StopOutcome> StopAsync(Func<bool> confirmForce)
    {
        Process? found = null;
        try
        {
            bool owned = _owned is { HasExited: false };
            Process? target = owned ? _owned : (found = FindExactProcess());
            if (target is null)
            {
                Stopping = false;
                TryUpdateRuntimeState("Stopped", null);
                return StopOutcome.Nothing;
            }

            string? reply = await ServerControlChannel.TrySendAsync(_install.ServerDirectory, ServerControlChannel.ExitCommand, ControlTimeoutMilliseconds);
            if (reply == ServerControlChannel.Accepted)
            {
                Stopping = true;
                TryUpdateRuntimeState("Stopping", target.Id);
                if (!await WaitForExitWithinAsync(target, 10_000))
                    return StopOutcome.StillShuttingDown;
            }
            else
            {
                if (!confirmForce())
                    return StopOutcome.Nothing;
                Stopping = true;
                TryUpdateRuntimeState("Stopping", target.Id);
                target.Kill(true);
                if (!await WaitForExitWithinAsync(target, 5_000))
                    return StopOutcome.StillRunning;
            }

            Stopping = false;
            TryUpdateRuntimeState("Stopped", null);
            return StopOutcome.Stopped;
        }
        catch (Exception)
        {
            Stopping = false;
            throw;
        }
        finally
        {
            found?.Dispose();
        }
    }

    public void Dispose()
    {
        // Nothing is held any more: the server writes its own console and is reached through its pipe.
    }

    private static async Task<bool> WaitForExitWithinAsync(Process process, int timeoutMilliseconds)
    {
        if (process.HasExited)
            return true;
        using var timeout = new CancellationTokenSource(timeoutMilliseconds);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return process.HasExited;
        }
    }

    private bool TryUpdateRuntimeState(string state, int? pid)
    {
        try
        {
            using var connection = new SQLiteConnection($"Data Source={_install.Database};Version=3;Pooling=False;Default Timeout=1");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE offline_runtime_status SET ServerState=@state, ServerPid=@pid, LastHeartbeatUtc=@now WHERE Id=1";
            command.Parameters.AddWithValue("@state", state);
            command.Parameters.AddWithValue("@pid", pid is null ? DBNull.Value : pid.Value);
            command.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));
            command.ExecuteNonQuery();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
