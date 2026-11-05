using System.Data.SQLite;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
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
/// Starts, stops and recognises the game server exactly as the launcher does: the server is the
/// <c>CoreServer.exe</c> of this installation (found by its full path, never by name alone), it is ready
/// when it listens on the game port, its console is kept in a bounded rolling log, and a server this
/// program started is stopped by sending it <c>exit</c> on its console.
/// </summary>
internal sealed class ServerControl
{
    public const int GamePort = 10300;

    private readonly Install _install;
    private Process? _owned;
    private RollingServerLog? _log;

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

    /// <summary>True while a server started by this program is alive (the only case where "exit" can reach it).</summary>
    public bool OwnsRunningServer => _owned is { HasExited: false };

    public void Start()
    {
        Directory.CreateDirectory(_install.LogsDirectory);
        _log?.Dispose();
        _log = new RollingServerLog(_install.ConsoleLog);
        var startInfo = new ProcessStartInfo(_install.ServerExecutable)
        {
            WorkingDirectory = _install.ServerDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, args) => { if (args.Data is not null) _log?.WriteLine(args.Data); };
        process.ErrorDataReceived += (_, args) => { if (args.Data is not null) _log?.WriteLine("ERROR: " + args.Data); };
        process.Exited += (_, _) =>
        {
            Stopping = false;
            Exited?.Invoke();
        };
        _owned = process;
        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch (Exception)
        {
            process.Dispose();
            _owned = null;
            throw;
        }

        // Runtime status is dashboard metadata, not a prerequisite for the server. During startup the
        // server may briefly own SQLite schema and world-load write locks, so a failed status update
        // must never close the server's redirected stdin.
        TryUpdateRuntimeState("Starting", process.Id);
    }

    /// <summary>
    /// Stops the server. A server this program started is asked to <c>exit</c> and given ten seconds; any other
    /// server of this installation is force-closed, but only after <paramref name="confirmForce"/> agrees.
    /// </summary>
    public async Task<StopOutcome> StopAsync(Func<bool> confirmForce)
    {
        Process? external = null;
        try
        {
            bool owns = _owned is { HasExited: false };
            if (!owns)
                external = FindExactProcess();

            if (!owns && external is not null && !confirmForce())
                return StopOutcome.Nothing;

            if (!owns && external is null)
            {
                Stopping = false;
                TryUpdateRuntimeState("Stopped", null);
                return StopOutcome.Nothing;
            }

            Stopping = true;
            TryUpdateRuntimeState("Stopping", owns ? _owned!.Id : external!.Id);

            if (owns)
            {
                _owned!.StandardInput.WriteLine("exit");
                _owned.StandardInput.Flush();
                if (!await WaitForExitWithinAsync(_owned, 10_000))
                    return StopOutcome.StillShuttingDown;
            }
            else
            {
                external!.Kill(true);
                if (!await WaitForExitWithinAsync(external, 5_000))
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
            external?.Dispose();
        }
    }

    public void Dispose()
    {
        _log?.Dispose();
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
