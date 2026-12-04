using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OfflineDaoc.Configuration;

// Linked into the launcher: validation, defaults and disk format have one owner.
// Version 3 (owner 2026-11-30) makes the battleground value a fixed count per realm and band
// (default 32); Solo, Group and RvR remain percentages that must total 100. Version 2 and
// version 1 files still load and are migrated.
public sealed record BotGoalWeights(int SoloPve, int GroupPve, int RvR, int Battlegrounds = 0)
{
    /// <summary>The three percentage goals; the battleground value is a fixed count, not part of the 100%.</summary>
    public int Total => SoloPve + GroupPve + RvR;
    public bool Allows(int kind) => kind switch { 0 => SoloPve > 0, 1 => GroupPve > 0, 2 => RvR > 0, 3 => Battlegrounds > 0, _ => false };

    // Version 3: the battleground target is a fixed count assigned by the allocator, never a random
    // per-bot roll. The roll only splits the remaining bots between solo PvE, group PvE and RvR.
    // excludeBattlegrounds is kept for source compatibility and no longer affects the roll.
    public int Choose(double roll, bool excludeGroup = false, bool excludeBattlegrounds = false)
    {
        if (!double.IsFinite(roll) || roll < 0 || roll >= 1) throw new ArgumentOutOfRangeException(nameof(roll));
        int group = excludeGroup ? 0 : GroupPve;
        int total = SoloPve + group + RvR;
        // Group-only populations must wait for a legal roster, not silently solo.
        if (total == 0) return 1;
        double value = roll * total;
        return value < SoloPve ? 0 : value < SoloPve + group ? 1 : 2;
    }
}

public sealed record BotGoalSettings
{
    public const string FileName = "bot-goals.json";
    public const int CurrentVersion = 3;
    public int Version { get; init; } = CurrentVersion;
    public required BotGoalWeights Levels1To14 { get; init; }
    public required BotGoalWeights Levels15To19 { get; init; }
    public required BotGoalWeights Levels20To24 { get; init; }
    public required BotGoalWeights Levels25To29 { get; init; }
    public required BotGoalWeights Levels30To35 { get; init; }
    public required BotGoalWeights Levels36To49 { get; init; }
    public required BotGoalWeights Level50 { get; init; }
    public static BotGoalSettings Defaults => new()
    {
        Levels1To14 = new(0, 100, 0, 0),
        Levels15To19 = new(10, 90, 0, 32),
        Levels20To24 = new(10, 90, 0, 32),
        Levels25To29 = new(10, 90, 0, 32),
        Levels30To35 = new(10, 90, 0, 32),
        Levels36To49 = new(10, 90, 0, 8),
        Level50 = new(0, 0, 100, 0),
    };

    /// <summary>The lowest level of the band that owns a level's goals (0 for 1–14, then 15, 20, 25, 30, 36, 50).</summary>
    public static int BandForLevel(int level) =>
        level >= 50 ? 50 : level >= 36 ? 36 : level >= 30 ? 30 : level >= 25 ? 25 : level >= 20 ? 20 : level >= 15 ? 15 : 0;

    public BotGoalWeights ForBand(int band) => band switch
    {
        50 => Level50,
        36 => Levels36To49,
        30 => Levels30To35,
        25 => Levels25To29,
        20 => Levels20To24,
        15 => Levels15To19,
        _ => Levels1To14,
    };

    public BotGoalWeights ForLevel(int level) => ForBand(BandForLevel(level));

    public void Validate()
    {
        if (Version != CurrentVersion) throw new InvalidDataException("Unsupported Bot Goals Setting version.");
        ValidateRow(Levels1To14, "Levels 1–14");
        ValidateRow(Levels15To19, "Levels 15–19");
        ValidateRow(Levels20To24, "Levels 20–24");
        ValidateRow(Levels25To29, "Levels 25–29");
        ValidateRow(Levels30To35, "Levels 30–35");
        ValidateRow(Levels36To49, "Levels 36–49");
        ValidateRow(Level50, "Level 50");
        if (Levels1To14.RvR != 0) throw new InvalidDataException("Levels 1–14 cannot have RvR goals.");
        if (Levels1To14.Battlegrounds != 0) throw new InvalidDataException("Levels 1-14 cannot have battleground goals (the battlegrounds are for levels 15-49).");
        if (Levels15To19.RvR != 0) throw new InvalidDataException("Levels 15–19 cannot have RvR goals.");
        if (Levels20To24.RvR != 0) throw new InvalidDataException("Levels 20–24 cannot have RvR goals.");
        if (Levels25To29.RvR != 0) throw new InvalidDataException("Levels 25–29 cannot have RvR goals.");
        if (Levels30To35.RvR != 0) throw new InvalidDataException("Levels 30–35 cannot have RvR goals.");
        // Levels 36-49 share a band, but only 45-49 have a bracket (Cathal Valley); the allocator
        // filters by BattlegroundBrackets.LevelHasBracket, so 36-44 never take the slot.
        if (Level50.Battlegrounds != 0) throw new InvalidDataException("Level 50 cannot have battleground goals (the battlegrounds are for levels 15-49).");
    }

    private static void ValidateRow(BotGoalWeights row, string name)
    {
        if (row == null || row.SoloPve < 0 || row.GroupPve < 0 || row.RvR < 0 || row.Battlegrounds < 0 ||
            row.SoloPve > 100 || row.GroupPve > 100 || row.RvR > 100 || row.Total != 100)
            throw new InvalidDataException(name + ": SoloPve, GroupPve and RvR must be 0–100 and add up to exactly 100%.");
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        IgnoreReadOnlyProperties = true,
    };

    public static BotGoalSettings Load(string path)
    {
        if (!File.Exists(path)) return Defaults;
        string text = File.ReadAllText(path);
        BotGoalSettings settings = ReadVersion(text) switch
        {
            1 => Migrate(JsonSerializer.Deserialize<LegacyBotGoalSettings>(text, Json)
                ?? throw new InvalidDataException("Bot Goals Setting file is empty.")),
            2 => MigrateV2(JsonSerializer.Deserialize<BotGoalSettings>(text, Json)
                ?? throw new InvalidDataException("Bot Goals Setting file is empty.")),
            CurrentVersion => JsonSerializer.Deserialize<BotGoalSettings>(text, Json)
                ?? throw new InvalidDataException("Bot Goals Setting file is empty."),
            _ => throw new InvalidDataException("Unsupported Bot Goals Setting version."),
        };
        settings.Validate();
        return settings;
    }

    private static int ReadVersion(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty(nameof(Version), out JsonElement element) ||
            !element.TryGetInt32(out int version))
            throw new InvalidDataException("Bot Goals Setting file has no version.");
        return version;
    }

    /// <summary>The three-row version-1 format; its rows become the seven level bands.</summary>
    private sealed record LegacyBotGoalSettings
    {
        public int Version { get; init; }
        public BotGoalWeights? Levels1To19 { get; init; }
        public BotGoalWeights? Levels20To49 { get; init; }
        public BotGoalWeights? Level50 { get; init; }
    }

    private static BotGoalSettings Migrate(LegacyBotGoalSettings legacy)
    {
        BotGoalWeights low = legacy.Levels1To19 ?? throw new InvalidDataException("Bot Goals Setting file is missing levels 1–19.");
        BotGoalWeights middle = legacy.Levels20To49 ?? throw new InvalidDataException("Bot Goals Setting file is missing levels 20–49.");
        BotGoalWeights fifty = legacy.Level50 ?? throw new InvalidDataException("Bot Goals Setting file is missing level 50.");
        // The old file was validated when it was written; reject a corrupt one instead of silently repairing it.
        ValidateLegacyRow(low, "Levels 1–19");
        ValidateLegacyRow(middle, "Levels 20–49");
        ValidateLegacyRow(fifty, "Level 50");
        if (low.RvR != 0) throw new InvalidDataException("Levels 1–19 cannot have RvR goals.");
        if (fifty.Battlegrounds != 0) throw new InvalidDataException("Level 50 cannot have battleground goals (the battlegrounds are for levels 15-49).");
        return new BotGoalSettings
        {
            Version = CurrentVersion,
            Levels1To14 = WithoutBattlegrounds(low),
            Levels15To19 = DefaultBattlegroundBand,
            Levels20To24 = DefaultBattlegroundBand,
            Levels25To29 = DefaultBattlegroundBand,
            Levels30To35 = DefaultBattlegroundBand,
            Levels36To49 = WithoutBattlegrounds(middle),
            Level50 = fifty with { Battlegrounds = 0 },
        };
    }

    /// <summary>Version 2 used battleground percentages; version 3 fixes the count and keeps the non-battleground PvE odds.</summary>
    private static BotGoalSettings MigrateV2(BotGoalSettings legacy)
    {
        if (legacy.Version != 2) throw new InvalidDataException("Unsupported legacy Bot Goals Setting version.");
        ValidateLegacyRow(legacy.Levels1To14, "Levels 1–14");
        ValidateLegacyRow(legacy.Levels15To19, "Levels 15–19");
        ValidateLegacyRow(legacy.Levels20To24, "Levels 20–24");
        ValidateLegacyRow(legacy.Levels25To29, "Levels 25–29");
        ValidateLegacyRow(legacy.Levels30To35, "Levels 30–35");
        ValidateLegacyRow(legacy.Levels36To49, "Levels 36–49");
        ValidateLegacyRow(legacy.Level50, "Level 50");
        if (legacy.Levels1To14.RvR != 0) throw new InvalidDataException("Levels 1–14 cannot have RvR goals.");
        if (legacy.Levels15To19.RvR != 0) throw new InvalidDataException("Levels 15–19 cannot have RvR goals.");
        if (legacy.Levels36To49.Battlegrounds != 0) throw new InvalidDataException("Levels 36-49 cannot have battleground goals (the battlegrounds are for levels 15-49).");
        if (legacy.Level50.Battlegrounds != 0) throw new InvalidDataException("Level 50 cannot have battleground goals (the battlegrounds are for levels 15-49).");
        return new BotGoalSettings
        {
            Version = CurrentVersion,
            Levels1To14 = WithoutBattlegrounds(legacy.Levels1To14),
            Levels15To19 = DefaultBattlegroundBand,
            Levels20To24 = DefaultBattlegroundBand,
            Levels25To29 = DefaultBattlegroundBand,
            Levels30To35 = DefaultBattlegroundBand,
            Levels36To49 = WithoutBattlegrounds(legacy.Levels36To49),
            Level50 = legacy.Level50 with { Battlegrounds = 0 },
        };
    }

    private static BotGoalWeights DefaultBattlegroundBand => new(10, 90, 0, 32);

    private static void ValidateLegacyRow(BotGoalWeights row, string name)
    {
        if (row == null || row.SoloPve < 0 || row.GroupPve < 0 || row.RvR < 0 || row.Battlegrounds < 0 ||
            row.SoloPve > 100 || row.GroupPve > 100 || row.RvR > 100 || row.Battlegrounds > 100 ||
            row.SoloPve + row.GroupPve + row.RvR + row.Battlegrounds != 100)
            throw new InvalidDataException(name + ": legacy percentages must be 0–100 and add up to exactly 100%.");
    }

    /// <summary>Versions 1 and 2 could give a battleground share to a band with no bracket; the old policy dropped it
    /// and spread the PvE goals over their own total. Keep the same odds after the split.</summary>
    private static BotGoalWeights WithoutBattlegrounds(BotGoalWeights row)
    {
        if (row.Battlegrounds == 0) return row;
        int total = row.SoloPve + row.GroupPve + row.RvR;
        if (total <= 0) return new BotGoalWeights(100, 0, 0);
        int solo = row.SoloPve * 100 / total;
        int group = row.GroupPve * 100 / total;
        int rvr = row.RvR * 100 / total;
        foreach (int index in new[] { 0, 1, 2 }.OrderByDescending(index => index switch
                 {
                     0 => row.SoloPve * 100 % total,
                     1 => row.GroupPve * 100 % total,
                     _ => row.RvR * 100 % total,
                 }).Take(100 - solo - group - rvr))
        {
            if (index == 0) solo++;
            else if (index == 1) group++;
            else rvr++;
        }
        return new BotGoalWeights(solo, group, rvr, 0);
    }

    public void Save(string path, Func<bool> serverStopped)
    {
        Validate();
        if (!serverStopped()) throw new InvalidOperationException("Stop the server before saving bot goals.");
        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        string temporary = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, this, Json);
                file.Flush(true);
            }
            if (!serverStopped()) throw new InvalidOperationException("The server started; bot goals were not saved.");
            File.Move(temporary, fullPath, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
