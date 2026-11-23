using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace OfflineDaoc.Launcher;

/// <summary>
/// Owner 2026-11-23: the server writes server-build.json at start-up (ServerBuildInfo in GameServer.dll). The
/// dashboard shows that build beside its own; the web dashboard gets it through /capabilities. If the file is
/// missing (the server has not run since the install) the installed GameServer.dll is the fallback.
/// </summary>
internal sealed record ServerBuild(string Version, string Commit, string BuildTime);

internal static class ServerBuildInfo
{
    public const string FileName = "server-build.json";

    public static ServerBuild Read(string serverDirectory)
    {
        string path = Path.Combine(serverDirectory, FileName);
        try
        {
            if (File.Exists(path))
            {
                ServerBuild? build = JsonSerializer.Deserialize<ServerBuild>(File.ReadAllText(path),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (build != null && !string.IsNullOrWhiteSpace(build.Version))
                    return build with { BuildTime = LocalTime(build.BuildTime) };
            }
        }
        catch
        {
            // Fall through to the installed assembly.
        }

        string dll = Path.Combine(serverDirectory, "GameServer.dll");
        try
        {
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(dll);
            string product = info.ProductVersion ?? info.FileVersion ?? string.Empty;
            string version = product;
            string commit = "?";
            int plus = product.IndexOf('+');
            if (plus >= 0)
            {
                version = product[..plus];
                commit = product[(plus + 1)..];
                if (commit.Length > 8) commit = commit[..8];
            }
            string buildTime = File.Exists(dll)
                ? File.GetLastWriteTimeUtc(dll).ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
                : "?";
            return new ServerBuild(string.IsNullOrWhiteSpace(version) ? "?" : version, commit, buildTime);
        }
        catch
        {
            return new ServerBuild("?", "?", "?");
        }
    }

    public static string Label(string serverDirectory)
    {
        ServerBuild build = Read(serverDirectory);
        return $"SERVER {build.Version} · commit {build.Commit} · build {build.BuildTime}";
    }

    private static string LocalTime(string value)
    {
        if (DateTime.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime utc))
            return utc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        return string.IsNullOrWhiteSpace(value) ? "?" : value;
    }
}
