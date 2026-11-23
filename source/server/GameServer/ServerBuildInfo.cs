using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using DOL.Events;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-23: the dashboard and the web dashboard must show the running server's build, not only their own.
/// The server writes its version, source revision and build time beside rvr-world.json at start-up; the dashboards
/// read this file (and fall back to the installed GameServer.dll when it is missing).
/// </summary>
public static class ServerBuildInfo
{
    public const string FileName = "server-build.json";
    private static readonly Logger Log = LoggerManager.Create(typeof(ServerBuildInfo));

    internal sealed record BuildInfo(string Version, string Commit, string BuildTime);

    [GameServerStartedEvent]
    public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
    {
        try
        {
            Assembly assembly = typeof(ServerBuildInfo).Assembly;
            string informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                                   ?? string.Empty;
            string version = informational;
            string commit = "?";
            int plus = informational.IndexOf('+');
            if (plus > 0)
            {
                version = informational[..plus];
                commit = informational[(plus + 1)..];
                int dirty = commit.IndexOf('.');
                if (dirty >= 0) commit = commit[..dirty];
                if (commit.Length > 8) commit = commit[..8];
            }
            if (string.IsNullOrWhiteSpace(version)) version = "?";

            string buildTime = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(attribute => string.Equals(attribute.Key, "BuildTime", StringComparison.Ordinal))?.Value
                ?? string.Empty;

            string path = Path.Combine(AppContext.BaseDirectory, FileName);
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(new BuildInfo(version, commit, buildTime)));
            File.Move(temporary, path, true);
            if (Log.IsInfoEnabled)
                Log.Info($"SERVER_BUILD version={version} commit={commit} buildTime={buildTime}");
        }
        catch (Exception exception)
        {
            Log.Warn($"SERVER_BUILD could not be written: {exception.Message}");
        }
    }
}
