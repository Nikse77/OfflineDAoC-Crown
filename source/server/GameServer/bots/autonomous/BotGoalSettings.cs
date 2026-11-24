using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OfflineDaoc.Configuration;

// Linked into the launcher: validation, defaults and disk format have one owner.
// Version 2 (owner 2026-11-24) gives every battleground bracket its own row, so each battleground's
// percentage is independent; version 1 files (three rows) still load and keep the same odds.
public sealed record BotGoalWeights(int SoloPve, int GroupPve, int RvR, int Battlegrounds = 0)
{
    public int Total => SoloPve + GroupPve + RvR + Battlegrounds;
    public bool Allows(int kind) => kind switch { 0 => SoloPve > 0, 1 => GroupPve > 0, 2 => RvR > 0, 3 => Battlegrounds > 0, _ => false };

    // excludeBattlegrounds: the level has no battleground bracket (1-14, 36-50).
    public int Choose(double roll, bool excludeGroup = false, bool excludeBattlegrounds = false)
    {
        if (!double.IsFinite(roll) || roll < 0 || roll >= 1) throw new ArgumentOutOfRangeException(nameof(roll));
        int group = excludeGroup ? 0 : GroupPve;
        int battlegrounds = excludeBattlegrounds ? 0 : Battlegrounds;
        int total = SoloPve + group + RvR + battlegrounds;
        // A battleground-only row grinds solo while no bracket fits; group-only populations must wait for a
        // legal roster, not silently solo.
        if (total == 0) return Battlegrounds > 0 && excludeBattlegrounds ? 0 : 1;
        double value = roll * total;
        return value < SoloPve ? 0 : value < SoloPve + group ? 1 : value < SoloPve + group + RvR ? 2 : 3;
    }
}

public sealed record BotGoalSettings
{
    public const string FileName = "bot-goals.json";
    public const int CurrentVersion = 2;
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
        Levels1To14 = new(60, 40, 0), Levels15To19 = new(60, 40, 0),
        Levels20To24 = new(40, 40, 20), Levels25To29 = new(40, 40, 20), Levels30To35 = new(40, 40, 20),
        Levels36To49 = new(40, 40, 20), Level50 = new(20, 40, 40),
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
        if (Levels1To14.Battlegrounds != 0) throw new InvalidDataException("Levels 1–14 cannot have battleground goals (the battlegrounds are for levels 15–35).");
        if (Levels15To19.RvR != 0) throw new InvalidDataException("Levels 15–19 cannot have RvR goals.");
        if (Levels36To49.Battlegrounds != 0) throw new InvalidDataException("Levels 36–49 cannot have battleground goals (the battlegrounds are for levels 15–35).");
        if (Level50.Battlegrounds != 0) throw new InvalidDataException("Level 50 cannot have battleground goals (the battlegrounds are for levels 15–35).");
    }

    private static void ValidateRow(BotGoalWeights row, string name)
    {
        if (row == null || row.SoloPve < 0 || row.GroupPve < 0 || row.RvR < 0 || row.Battlegrounds < 0 ||
            row.SoloPve > 100 || row.GroupPve > 100 || row.RvR > 100 || row.Battlegrounds > 100 || row.Total != 100)
            throw new InvalidDataException(name + ": percentages must be 0–100 and add up to exactly 100%.");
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

    /// <summary>The three-row format used before 2026-11-24; its rows become the seven level bands.</summary>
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
        ValidateRow(low, "Levels 1–19");
        ValidateRow(middle, "Levels 20–49");
        ValidateRow(fifty, "Level 50");
        if (low.RvR != 0) throw new InvalidDataException("Levels 1–19 cannot have RvR goals.");
        if (fifty.Battlegrounds != 0) throw new InvalidDataException("Level 50 cannot have battleground goals (the battlegrounds are for levels 15–35).");
        return new BotGoalSettings
        {
            Levels1To14 = WithoutBattlegrounds(low),
            Levels15To19 = low,
            Levels20To24 = middle,
            Levels25To29 = middle,
            Levels30To35 = middle,
            Levels36To49 = WithoutBattlegrounds(middle),
            Level50 = fifty,
        };
    }

    /// <summary>Version 1 could give a battleground share to a band with no bracket; the old policy dropped it and
    /// spread the PvE goals over their own total. Keep the same odds after the split.</summary>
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
