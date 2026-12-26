using System.IO;

namespace OfflineDaoc.ArmorSets.Studio;

/// <summary>Finds the install's client folder (runtime\client-opendaoc): given, remembered, or the install the program sits in.</summary>
public static class ClientLocator
{
    public static readonly string SettingsFile =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OfflineDaoc", "armor-set-studio.txt");

    public static bool IsClient(string? folder) => !string.IsNullOrWhiteSpace(folder) &&
        File.Exists(Path.Combine(folder, "app", ArmorWorkspace.GameDataPath)) &&
        File.Exists(Path.Combine(folder, ArmorWorkspace.SetsFolder, SetList.FileName));

    /// <summary>
    /// The given folder; else the install the program sits in (runtime\armor-set-studio next to runtime\client-opendaoc, found
    /// walking up); else the folder remembered from the last run. Null when none is a client folder.
    /// </summary>
    public static string? Find(string? given = null)
    {
        if (IsClient(given)) return Path.GetFullPath(given!);
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            foreach (string candidate in new[] { "client-opendaoc", Path.Combine("runtime", "client-opendaoc"), Path.Combine("playable", "runtime", "client-opendaoc") })
                if (IsClient(Path.Combine(dir.FullName, candidate)))
                    return Path.Combine(dir.FullName, candidate);
        try
        {
            if (File.Exists(SettingsFile) && File.ReadAllText(SettingsFile).Trim() is { Length: > 0 } saved && IsClient(saved)) return saved;
        }
        catch (IOException) { }
        return null;
    }

    public static void Remember(string client)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, client);
        }
        catch (IOException) { }
    }
}
