using System.Reflection;

namespace OfflineDaoc.Launcher;

/// <summary>
/// The product version, read from the running program's own version information. The number is defined once, in the
/// VERSION file at the root of the repository, and is written into every program by Version.props when it is built.
/// </summary>
internal static class AppVersion
{
    public static string Current { get; } = Read();

    private static string Read()
    {
        string? version = typeof(AppVersion).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(version))
            return "?";
        int build = version.IndexOf('+');
        return build > 0 ? version[..build] : version;
    }
}
