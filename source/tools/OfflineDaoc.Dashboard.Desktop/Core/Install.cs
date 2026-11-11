using System.IO;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>The folders of the Offline DAoC installation this dashboard watches and controls.</summary>
internal sealed class Install
{
    public const string DatabaseFile = "opendaoc.sqlite3.db";

    public Install(string runtime)
    {
        Runtime = Path.GetFullPath(runtime).TrimEnd(Path.DirectorySeparatorChar);
    }

    /// <summary>The installation's <c>runtime</c> folder (the launcher's own root in an original-client install).</summary>
    public string Runtime { get; }

    /// <summary>The folder that holds <c>runtime</c>.</summary>
    public string Root => Path.GetFullPath(Path.Combine(Runtime, ".."));

    public string Database => Path.Combine(Runtime, "data", DatabaseFile);
    public string ServerDirectory => Path.Combine(Runtime, "server");
    public string ServerExecutable => Path.Combine(ServerDirectory, "CoreServer.exe");
    public string LogsDirectory => Path.Combine(Runtime, "logs");
    public string ConsoleLog => Path.Combine(LogsDirectory, "server-console.log");
    public string EventRecords => Path.Combine(ServerDirectory, "realm-event-records.sqlite3");

    /// <summary>
    /// Finds the runtime folder: an explicit path, the OFFLINEDAOC_RUNTIME variable, the folder this program
    /// sits in or under (the normal case, <c>runtime\dashboard</c>), and last the most recently used
    /// <c>playable*</c> installation beside a development build.
    /// </summary>
    public static Install? Locate(string? explicitPath, bool clientOnly = false)
    {
        Func<string, bool> isRuntime = clientOnly ? HasClient : IsRuntime;
        foreach (string? candidate in new[] { explicitPath, Environment.GetEnvironmentVariable("OFFLINEDAOC_RUNTIME") })
        {
            if (!string.IsNullOrWhiteSpace(candidate) && isRuntime(candidate))
                return new Install(candidate);
        }

        var ancestors = new List<string>();
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            ancestors.Add(directory.FullName);

        foreach (string directory in ancestors)
        {
            if (isRuntime(directory)) return new Install(directory);
            string nested = Path.Combine(directory, "runtime");
            if (isRuntime(nested)) return new Install(nested);
        }

        if (clientOnly) return null;

        string? best = null;
        DateTime bestStamp = DateTime.MinValue;
        foreach (string directory in ancestors.Take(8))
        {
            IEnumerable<string> siblings;
            try { siblings = Directory.EnumerateDirectories(directory, "playable*", SearchOption.TopDirectoryOnly).ToList(); }
            catch (Exception) { continue; }
            foreach (string sibling in siblings)
            {
                string runtime = Path.Combine(sibling, "runtime");
                if (!IsRuntime(runtime)) continue;
                DateTime stamp = File.GetLastWriteTime(Path.Combine(runtime, "data", DatabaseFile));
                if (stamp > bestStamp) { bestStamp = stamp; best = runtime; }
            }
        }

        return best == null ? null : new Install(best);
    }

    /// <summary>A runtime folder that holds the game client (the client computer has no database).</summary>
    private static bool HasClient(string directory) =>
        File.Exists(Path.Combine(directory, "client-opendaoc", "app", "game.dll")) ||
        File.Exists(Path.Combine(directory, "client", "game.dll"));

    private static bool IsRuntime(string directory) =>
        File.Exists(Path.Combine(directory, "data", DatabaseFile));
}
