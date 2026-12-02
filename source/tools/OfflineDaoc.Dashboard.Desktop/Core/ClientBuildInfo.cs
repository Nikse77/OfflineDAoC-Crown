using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace OfflineDaoc.Launcher;

/// <summary>Owner 2026-12-02: the client-only program has its own version (VERSION.CLIENT). The
/// desktop dashboard reads it from the installed client DLL, beside its own version and the server's.</summary>
internal sealed record ClientBuild(string Version, string Commit, string BuildTime);

internal static class ClientBuildInfo
{
    public const string FolderName = "dashboard-client";
    public const string FileName = "OfflineDaoc.Dashboard.Desktop.Client.dll";

    public static ClientBuild Read(string runtimeDirectory)
    {
        string dll = Path.Combine(runtimeDirectory, FolderName, FileName);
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
            return new ClientBuild(string.IsNullOrWhiteSpace(version) ? "?" : version, commit, buildTime);
        }
        catch
        {
            return new ClientBuild("?", "?", "?");
        }
    }

    public static string Label(string runtimeDirectory)
    {
        ClientBuild build = Read(runtimeDirectory);
        return $"CLIENT-ONLY {build.Version} - commit {build.Commit} - build {build.BuildTime}";
    }
}
