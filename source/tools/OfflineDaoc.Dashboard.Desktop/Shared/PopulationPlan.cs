using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OfflineDaoc.Launcher;

/// <summary>
/// Pure decisions for the dashboard's automatic population: creation batches, capped level bands,
/// primary roles and parking/resume choices. The dashboard owns Desired; the server owns Effective
/// and Pausable.
/// </summary>
internal static class PopulationPlan
{
    internal const string ActiveState = "active";
    internal const string ParkedState = "parked";
    internal const string PendingState = "pending";
    internal const int ResumeProtectionHours = 24;

    /// <summary>The owner's primary-role priority, most important first; the backlog is parked in reverse.</summary>
    internal static readonly BotCharacterGenerator.Role[] RolePriority =
    [
        BotCharacterGenerator.Role.Speed,
        BotCharacterGenerator.Role.Healer,
        BotCharacterGenerator.Role.Control,
        BotCharacterGenerator.Role.Tank,
        BotCharacterGenerator.Role.Attacker,
        BotCharacterGenerator.Role.Stealth,
    ];

    internal static PopulationBand BandForLevel(int level) =>
        level >= 50 ? PopulationBand.Level50 : level is >= 36 and <= 49 ? PopulationBand.Levels36To49 : PopulationBand.None;

    /// <summary>The first role in the owner's priority order: Speed, Healer, Control, Tank, Attacker, Stealth.</summary>
    internal static BotCharacterGenerator.Role PrimaryRole(int classId)
    {
        BotCharacterGenerator.Role roles = BotCharacterGenerator.RolesOf(classId);
        foreach (BotCharacterGenerator.Role role in RolePriority)
            if (roles.HasFlag(role)) return role;
        return BotCharacterGenerator.Role.Attacker;
    }

    internal static bool IsParked(string? desired) =>
        string.Equals(desired, ParkedState, StringComparison.OrdinalIgnoreCase);

    internal static bool IsActive(PopulationBotState bot) => !bot.IsRetired && !IsParked(bot.Desired);

    /// <summary>Online, in a real town-idle pause, solo, and the server has not forgotten it.</summary>
    internal static bool IsPausable(PopulationBotState bot) =>
        bot.IsOnline && !bot.IsRetired && !IsParked(bot.Desired) && !bot.InGroup && bot.Pausable &&
        string.Equals(bot.Effective, ActiveState, StringComparison.OrdinalIgnoreCase);

    internal static bool IsResumeReason(string? reason) =>
        !string.IsNullOrEmpty(reason) && reason.Contains("resume", StringComparison.OrdinalIgnoreCase);

    /// <summary>After a resume the bot stays protected from parking for 24 hours.</summary>
    internal static bool IsProtectedFromParking(PopulationBotState bot, DateTime nowUtc)
    {
        if (!IsResumeReason(bot.DesiredReason)) return false;
        if (!TryParseUtc(bot.ResumedUtc, out DateTime resumedUtc)) return true;
        return nowUtc.ToUniversalTime() < resumedUtc.AddHours(ResumeProtectionHours);
    }

    /// <summary>An offline bot is already safe to keep parked; an online one must be in a true town-idle pause.</summary>
    internal static bool CanParkEntrant(PopulationBotState entrant, DateTime nowUtc) =>
        IsActive(entrant) && !IsProtectedFromParking(entrant, nowUtc) &&
        (!entrant.IsOnline || (!entrant.InGroup && IsPausable(entrant)));

    /// <summary>A random pausable bot of the entrant's own primary role, excluding the entrant itself.</summary>
    internal static PopulationBotState? ChooseSameRoleCandidate(PopulationBotState entrant,
        IEnumerable<PopulationBotState> band, DateTime nowUtc, Random random)
    {
        BotCharacterGenerator.Role role = entrant.PrimaryRole;
        var candidates = band.Where(bot => bot.BotId != entrant.BotId && IsActive(bot) && bot.PrimaryRole == role &&
            IsPausable(bot) && !IsProtectedFromParking(bot, nowUtc)).ToList();
        return candidates.Count == 0 ? null : candidates[random.Next(candidates.Count)];
    }

    /// <summary>
    /// The new entrant replaces a pausable bot of its own role; when none exists it is parked itself.
    /// A null action means the cap slips this cycle (grouped or not safely pausable, no candidate).
    /// </summary>
    internal static PopulationAction? DecideNewEntrant(PopulationBotState entrant,
        IEnumerable<PopulationBotState> band, DateTime nowUtc, Random random, string reason)
    {
        if (!IsActive(entrant)) return null;
        PopulationBotState? candidate = ChooseSameRoleCandidate(entrant, band, nowUtc, random);
        if (candidate != null)
            return new PopulationAction(candidate.BotId, PopulationActionKind.Park, candidate.PrimaryRole, reason);
        if (!CanParkEntrant(entrant, nowUtc)) return null;
        return new PopulationAction(entrant.BotId, PopulationActionKind.Park, entrant.PrimaryRole, reason);
    }

    /// <summary>
    /// The backlog above a cap is parked from the least important role first: Stealth, Attacker, Tank,
    /// Control, Healer, Speed. An offline active bot is already safe; an online one must be pausable.
    /// </summary>
    internal static PopulationBotState? ChooseBacklogCandidate(IEnumerable<PopulationBotState> band,
        DateTime nowUtc, Random random)
    {
        var candidates = band.Where(bot => IsActive(bot) && !IsProtectedFromParking(bot, nowUtc) &&
            (IsPausable(bot) || !bot.IsOnline)).ToList();
        if (candidates.Count == 0) return null;
        int leastImportant = candidates.Max(bot => (int)bot.PrimaryRole);
        var roleCandidates = candidates.Where(bot => (int)bot.PrimaryRole == leastImportant).ToList();
        return roleCandidates[random.Next(roleCandidates.Count)];
    }

    /// <summary>The oldest parked bot of the same primary role; null leaves the slot empty.</summary>
    internal static PopulationBotState? ChooseOldestParked(BotCharacterGenerator.Role role,
        IEnumerable<PopulationBotState> band)
    {
        var candidates = band.Where(bot => bot.PrimaryRole == role && !bot.IsRetired &&
            IsParked(bot.Desired) && string.Equals(bot.Effective, ParkedState, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return candidates.Count == 0 ? null : candidates
            .OrderBy(bot => ParkedAtUtc(bot) ?? DateTime.MaxValue)
            .ThenBy(bot => bot.BotId)
            .First();
    }

    private static DateTime? ParkedAtUtc(PopulationBotState bot) =>
        TryParseUtc(bot.EffectiveUtc, out DateTime effective) ? effective :
        TryParseUtc(bot.DesiredUtc, out DateTime desired) ? desired : null;

    private static bool TryParseUtc(string? value, out DateTime parsed)
    {
        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out parsed))
        {
            parsed = parsed.ToUniversalTime();
            return true;
        }

        parsed = default;
        return false;
    }

    /// <summary>The 3% stealth bots are added on top of the requested normal batch, so they must not fill
    /// the 1–14 normal target. The class counts come from one realm and the 1–14 level band.</summary>
    internal static (int Normal, int Stealth) SplitBand(IEnumerable<(int ClassId, int Count)> classCounts)
    {
        int normal = 0, stealth = 0;
        foreach ((int classId, int count) in classCounts)
        {
            if (BotCharacterGenerator.IsStealthClass(classId)) stealth += count;
            else normal += count;
        }

        return (normal, stealth);
    }

    internal static int NextCreation(int current, int target, int batch, int total, int totalCap)
    {
        int deficit = Math.Max(0, target - current);
        if (deficit == 0 || batch <= 0) return 0;
        int room = totalCap > 0 ? Math.Max(0, totalCap - total) : int.MaxValue;
        return Math.Min(Math.Min(deficit, batch), room);
    }
}

internal enum PopulationBand
{
    None = 0,
    Levels36To49 = 36,
    Level50 = 50,
}

internal enum PopulationActionKind
{
    Park,
    Resume,
}

/// <summary>One roster row joined with its server-owned parking state.</summary>
internal sealed record PopulationBotState(
    long BotId,
    int Realm,
    int Level,
    int ClassId,
    bool IsOnline,
    bool IsRetired,
    string Desired,
    string Effective,
    bool Pausable,
    bool InGroup,
    string DesiredUtc,
    string EffectiveUtc,
    string ResumedUtc,
    string DesiredReason)
{
    public PopulationBand Band => PopulationPlan.BandForLevel(Level);
    public BotCharacterGenerator.Role PrimaryRole => PopulationPlan.PrimaryRole(ClassId);
}

internal sealed record PopulationAction(long BotId, PopulationActionKind Kind,
    BotCharacterGenerator.Role Role, string Reason);
