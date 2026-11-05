namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>The launcher's wording and number formats, so both programs say the same thing.</summary>
internal static class Text
{
    public static string RealmName(int value) => value switch { 1 => "Albion", 2 => "Midgard", 3 => "Hibernia", _ => "Unknown" };

    public static string GenderName(int value) => value switch { 1 => "Male", 2 => "Female", _ => "—" };

    public static (string Realm, string Name) ClassInfo(int id) => id switch
    {
        1 => ("Albion", "Paladin"), 2 => ("Albion", "Armsman"), 3 => ("Albion", "Scout"), 4 => ("Albion", "Minstrel"),
        5 => ("Albion", "Theurgist"), 6 => ("Albion", "Cleric"), 7 => ("Albion", "Wizard"), 8 => ("Albion", "Sorcerer"),
        9 => ("Albion", "Infiltrator"), 10 => ("Albion", "Friar"), 11 => ("Albion", "Mercenary"), 12 => ("Albion", "Necromancer"),
        13 => ("Albion", "Cabalist"), 19 => ("Albion", "Reaver"),
        21 => ("Midgard", "Thane"), 22 => ("Midgard", "Warrior"), 23 => ("Midgard", "Shadowblade"), 24 => ("Midgard", "Skald"),
        25 => ("Midgard", "Hunter"), 26 => ("Midgard", "Healer"), 27 => ("Midgard", "Spiritmaster"), 28 => ("Midgard", "Shaman"),
        29 => ("Midgard", "Runemaster"), 30 => ("Midgard", "Bonedancer"), 31 => ("Midgard", "Berserker"), 32 => ("Midgard", "Savage"),
        40 => ("Hibernia", "Eldritch"), 41 => ("Hibernia", "Enchanter"), 42 => ("Hibernia", "Mentalist"), 43 => ("Hibernia", "Blademaster"),
        44 => ("Hibernia", "Hero"), 45 => ("Hibernia", "Champion"), 46 => ("Hibernia", "Warden"), 47 => ("Hibernia", "Druid"),
        48 => ("Hibernia", "Bard"), 49 => ("Hibernia", "Nightshade"), 50 => ("Hibernia", "Ranger"), 55 => ("Hibernia", "Animist"),
        56 => ("Hibernia", "Valewalker"),
        _ => ("Unknown", $"Class {id}"),
    };

    public static string FormatBotActivity(string activity, string goal, string target, string destination, string progress, bool isOnline)
    {
        activity = activity?.Trim() ?? string.Empty;
        goal = goal?.Trim() ?? string.Empty;
        target = target?.Trim() ?? string.Empty;
        destination = destination?.Trim() ?? string.Empty;
        progress = progress?.Trim() ?? string.Empty;

        var details = new List<string>(3);
        if (goal.Length > 0) details.Add(goal);
        if (destination.Length > 0 && !goal.Contains(destination, StringComparison.OrdinalIgnoreCase)) details.Add(destination);
        if (target.Length > 0 && !goal.Contains(target, StringComparison.OrdinalIgnoreCase)) details.Add($"Target: {target}");
        if (progress.Length > 0) details.Add(progress);
        string live = details.Count > 0 ? string.Join(" — ", details) : activity.Length > 0 ? activity : "Choosing next activity";
        if (isOnline && activity.Length > 0 && !live.StartsWith(activity, StringComparison.OrdinalIgnoreCase))
            live = $"{activity}: {live}";
        return isOnline ? live : $"Parked — resumes {live}";
    }

    public static string FormatCopper(long copper)
    {
        long platinum = copper / 1_000_000;
        long gold = copper % 1_000_000 / 10_000;
        long silver = copper % 10_000 / 100;
        long remainder = copper % 100;
        var parts = new List<string>(4);
        if (platinum > 0) parts.Add($"{platinum}p");
        if (gold > 0) parts.Add($"{gold}g");
        if (silver > 0) parts.Add($"{silver}s");
        if (remainder > 0 || parts.Count == 0) parts.Add($"{remainder}c");
        return string.Join(" ", parts);
    }

    public static string FormatEventTimer(string phase, long milliseconds) =>
        phase == "Waiting" || phase == "Staging" && milliseconds <= 0 ? "Waiting" :
        string.IsNullOrEmpty(phase) ? "—" : $"{phase} {Math.Max(0, milliseconds) / 60000}:{Math.Max(0, milliseconds) / 1000 % 60:00}";

    public static string FormatAutoRefreshRemaining(TimeSpan remaining)
    {
        int seconds = Math.Max(0, (int)Math.Ceiling(remaining.TotalSeconds));
        return $"{seconds / 60}:{seconds % 60:00}";
    }
}
