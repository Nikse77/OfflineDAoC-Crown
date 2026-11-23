using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace OfflineDaoc.Launcher;

/// <summary>
/// The product version, read from the running program's own version information. The number is defined once, in the
/// VERSION file at the root of the repository, and is written into every program by Version.props when it is built.
/// The same build also carries the source revision and the build time, so the dashboards can show exactly which
/// commit and which build is running.
/// </summary>
internal static class AppVersion
{
    private static string InformationalVersion =>
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? string.Empty;

    public static string Current { get; } = ReadVersion();

    /// <summary>The short source revision (first eight characters), or "?" when the build has no revision.</summary>
    public static string Commit { get; } = ReadCommit();

    /// <summary>The local date and time of the build, or "?" when the assembly carries no build time.</summary>
    public static string BuildTime { get; } = ReadBuildTime();

    public static string Label => $"VERSION {Current} · commit {Commit} · build {BuildTime}";

    private static string ReadVersion()
    {
        string version = InformationalVersion;
        if (string.IsNullOrWhiteSpace(version))
            return "?";
        int build = version.IndexOf('+');
        return build > 0 ? version[..build] : version;
    }

    private static string ReadCommit()
    {
        string version = InformationalVersion;
        int build = version.IndexOf('+');
        if (build < 0 || build + 1 >= version.Length)
            return "?";
        string commit = version[(build + 1)..];
        int dirty = commit.IndexOf('.');
        if (dirty >= 0)
            commit = commit[..dirty];
        return commit.Length > 8 ? commit[..8] : commit;
    }

    private static string ReadBuildTime()
    {
        AssemblyMetadataAttribute? metadata = typeof(AppVersion).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => string.Equals(attribute.Key, "BuildTime", StringComparison.Ordinal));
        if (metadata?.Value is { Length: > 0 } value &&
            DateTime.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime utc))
            return utc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

        string location = typeof(AppVersion).Assembly.Location;
        if (!string.IsNullOrWhiteSpace(location) && File.Exists(location))
            return File.GetLastWriteTimeUtc(location).ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

        return "?";
    }
}
