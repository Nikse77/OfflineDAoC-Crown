namespace OfflineDaoc.Launcher.Tests;

/// <summary>The product version as written in the VERSION file at the root of the repository (its one definition).</summary>
internal static class RepositoryVersion
{
    public static string Text { get; } = Read();

    private static string Read()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            string file = Path.Combine(folder.FullName, "VERSION");
            if (File.Exists(file) && File.Exists(Path.Combine(folder.FullName, "Version.props")))
                return File.ReadAllText(file).Trim();
        }

        throw new FileNotFoundException("The VERSION file at the root of the repository was not found.");
    }
}
