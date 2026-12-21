using System;
using System.IO;

namespace OfflineDaoc.Launcher;

/// <summary>
/// Owner 2026-12-21: the client is started as daoccrown.exe, a copy of game.dll beside it (it was game.exe; AMD Adrenalin
/// takes only a program ending in .exe). The old game.exe and game.dll itself are still recognised as the game. Pure.
/// </summary>
public static class GameExecutable
{
    public const string FileName = "daoccrown.exe";
    public const string ProcessName = "daoccrown";
    public const string LegacyFileName = "game.exe";
    public const string LegacyProcessName = "game";
    public const string Library = "game.dll";

    /// <summary>The process names of a running client, without ".exe".</summary>
    public static readonly string[] ProcessNames = [ProcessName, LegacyProcessName];

    /// <summary>True for daoccrown.exe, the old game.exe and game.dll, case ignored; a path is reduced to its file name.</summary>
    public static bool IsGameFile(string? path)
    {
        string name = Path.GetFileName(path ?? string.Empty);
        return name.Equals(FileName, StringComparison.OrdinalIgnoreCase) ||
               name.Equals(LegacyFileName, StringComparison.OrdinalIgnoreCase) ||
               name.Equals(Library, StringComparison.OrdinalIgnoreCase);
    }
}
