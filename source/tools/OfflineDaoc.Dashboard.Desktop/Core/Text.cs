namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>The launcher's wording and number formats, so both programs say the same thing.</summary>
internal static class Text
{
    public static string RealmName(int value) => value switch { 1 => "Albion", 2 => "Midgard", 3 => "Hibernia", _ => "Unknown" };

    // The server's player table (GamePlayer.REALMPOINTS_FOR_LEVEL, realm level 0 to 130): realm points needed for each level.
    private static readonly long[] RealmPointsForLevel =
    [
        0, 0, 25, 125, 350, 750, 1375, 2275, 3500, 5100, 7125, 9625, 12650, 16250, 20475, 25375, 31000, 37400, 44625, 52725,
        61750, 71750, 82775, 94875, 108100, 122500, 138125, 155025, 173250, 192850, 213875, 236375, 260400, 286000, 313225,
        342125, 372750, 405150, 439375, 475475, 513500, 553500, 595525, 639625, 685850, 734250, 784875, 837775, 893000, 950600,
        1010625, 1073125, 1138150, 1205750, 1275975, 1348875, 1424500, 1502900, 1584125, 1668225, 1755250, 1845250, 1938275,
        2034375, 2133600, 2236000, 2341625, 2450525, 2562750, 2678350, 2797375, 2919875, 3045900, 3175500, 3308725, 3445625,
        3586250, 3730650, 3878875, 4030975, 4187000, 4347000, 4511025, 4679125, 4851350, 5027750, 5208375, 5393275, 5582500,
        5776100, 5974125, 6176625, 6383650, 6595250, 6811475, 7032375, 7258000, 7488400, 7723625, 7963725, 8208750, 9111713,
        10114001, 11226541, 12461460, 13832221, 15353765, 17042680, 18917374, 20998286, 23308097, 25871988, 28717906, 31876876,
        35383333, 39275499, 43595804, 48391343, 53714390, 59622973, 66181501, 73461466, 81542227, 90511872, 100468178,
        111519678, 123786843, 137403395, 152517769, 169294723, 187917143,
    ];

    public static int RealmLevelFor(long realmPoints)
    {
        for (int level = RealmPointsForLevel.Length - 1; level > 0; level--)
            if (RealmPointsForLevel[level] <= realmPoints) return level;
        return 0;
    }

    /// <summary>Realm level 31 is rank 4 level 1 ("4L1"); level 43 is "5L3".</summary>
    public static string RealmRankName(int realmLevel) => $"{realmLevel / 10 + 1}L{realmLevel % 10}";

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
