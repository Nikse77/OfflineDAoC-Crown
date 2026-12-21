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

    /// <summary>The lowest-level pausable bot of the entrant's own primary role, excluding the entrant itself.</summary>
    internal static PopulationBotState? ChooseSameRoleCandidate(PopulationBotState entrant,
        IEnumerable<PopulationBotState> band, DateTime nowUtc)
    {
        BotCharacterGenerator.Role role = entrant.PrimaryRole;
        var candidates = band.Where(bot => bot.BotId != entrant.BotId && IsActive(bot) && bot.PrimaryRole == role &&
            IsPausable(bot) && !IsProtectedFromParking(bot, nowUtc)).ToList();
        return candidates.Count == 0
            ? null
            : candidates.OrderBy(bot => bot.Level).ThenBy(bot => bot.BotId).First();
    }

    /// <summary>
    /// The lower of the new entrant and its lowest same-role pausable bot is parked. A strictly
    /// lower entrant that cannot be parked slips the cap instead of parking a higher bot. Equal
    /// levels park the entrant when possible, otherwise the candidate.
    /// </summary>
    internal static PopulationAction? DecideNewEntrant(PopulationBotState entrant,
        IEnumerable<PopulationBotState> band, DateTime nowUtc, string reason)
    {
        if (!IsActive(entrant)) return null;
        PopulationAction Park(PopulationBotState bot) =>
            new(bot.BotId, PopulationActionKind.Park, bot.PrimaryRole, reason);
        PopulationBotState? candidate = ChooseSameRoleCandidate(entrant, band, nowUtc);
        bool canParkEntrant = CanParkEntrant(entrant, nowUtc);
        if (candidate == null)
            return canParkEntrant ? Park(entrant) : null;
        if (entrant.Level < candidate.Level)
            return canParkEntrant ? Park(entrant) : null;
        if (entrant.Level == candidate.Level && canParkEntrant)
            return Park(entrant);
        return Park(candidate);
    }

    /// <summary>
    /// The party-of-eight quotas for a band cap. The 3% stealth share is inside the cap; normal
    /// slots are allocated by largest remainder in the owner's role priority order (Midgard has two
    /// control and two attacker places, the other realms one control and three attackers).
    /// </summary>
    internal static IReadOnlyDictionary<BotCharacterGenerator.Role, int> RoleTargets(int realm, int cap)
    {
        cap = Math.Max(0, cap);
        int normal = 0, stealth = 0;
        for (int candidate = cap; candidate >= 0; candidate--)
        {
            int candidateStealth = (candidate * 3 + 99) / 100;
            if (candidate + candidateStealth <= cap)
            {
                normal = candidate;
                stealth = candidateStealth;
                break;
            }
        }

        int leftover = Math.Max(0, cap - normal - stealth);
        (BotCharacterGenerator.Role Role, int Parts)[] shares = realm == 2
            ? [(BotCharacterGenerator.Role.Speed, 1), (BotCharacterGenerator.Role.Healer, 2),
               (BotCharacterGenerator.Role.Control, 2), (BotCharacterGenerator.Role.Tank, 1),
               (BotCharacterGenerator.Role.Attacker, 2)]
            : [(BotCharacterGenerator.Role.Speed, 1), (BotCharacterGenerator.Role.Healer, 2),
               (BotCharacterGenerator.Role.Control, 1), (BotCharacterGenerator.Role.Tank, 1),
               (BotCharacterGenerator.Role.Attacker, 3)];
        var targets = shares.ToDictionary(share => share.Role, share => normal * share.Parts / 8);
        int assigned = targets.Values.Sum();
        var remainders = shares
            .Select(share => (share.Role, Remainder: normal * share.Parts % 8))
            .OrderByDescending(share => share.Remainder)
            .ThenBy(share => RoleRank(share.Role))
            .ToArray();
        int remaining = normal + leftover - assigned;
        for (int index = 0; index < remaining; index++)
            targets[remainders[index % remainders.Length].Role]++;
        targets[BotCharacterGenerator.Role.Stealth] = stealth;
        return targets;
    }

    /// <summary>The lowest-level parkable bot from a role above its quota; never a role at or below it.</summary>
    internal static PopulationBotState? ChooseQuotaParkCandidate(IEnumerable<PopulationBotState> band,
        IReadOnlyDictionary<BotCharacterGenerator.Role, int> targets, DateTime nowUtc)
    {
        var active = band.Where(IsActive).ToList();
        var excess = targets
            .Select(pair => (pair.Key, Excess: active.Count(bot => bot.PrimaryRole == pair.Key) - pair.Value))
            .Where(pair => pair.Excess > 0)
            .OrderByDescending(pair => pair.Excess)
            .ThenByDescending(pair => RoleRank(pair.Key))
            .ToList();
        foreach ((BotCharacterGenerator.Role role, _) in excess)
        {
            var candidates = active.Where(bot => bot.PrimaryRole == role && CanParkEntrant(bot, nowUtc)).ToList();
            if (candidates.Count > 0)
                return candidates.OrderBy(bot => bot.Level).ThenBy(bot => bot.BotId).First();
        }

        return null;
    }

    /// <summary>The highest-level parked bot of a role below its quota; a role with no parked bot is skipped.</summary>
    internal static PopulationBotState? ChooseQuotaResumeCandidate(IEnumerable<PopulationBotState> band,
        IReadOnlyDictionary<BotCharacterGenerator.Role, int> targets)
    {
        var states = band.ToList();
        var active = states.Where(IsActive).ToList();
        var deficits = targets
            .Select(pair => (pair.Key, Deficit: pair.Value - active.Count(bot => bot.PrimaryRole == pair.Key)))
            .Where(pair => pair.Deficit > 0)
            .OrderByDescending(pair => pair.Deficit)
            .ThenBy(pair => RoleRank(pair.Key))
            .ToList();
        foreach ((BotCharacterGenerator.Role role, _) in deficits)
        {
            PopulationBotState? candidate = ChooseHighestParked(role, states);
            if (candidate != null) return candidate;
        }

        return null;
    }

    /// <summary>
    /// Reconciles one realm/band to its cap and party quotas. Above the cap it parks only roles over
    /// quota; below it resumes roles under quota; at the cap it swaps excess roles for parked deficits.
    /// A swap never parks a bot unless a parked replacement exists, so it cannot leave a hole.
    /// </summary>
    internal static PopulationBandResult ReconcileBand(int realm, PopulationBand band, int cap,
        IReadOnlyList<PopulationBotState> states, DateTime nowUtc, string reason)
    {
        var working = states.Where(state => state.Realm == realm && state.Band == band).ToList();
        IReadOnlyDictionary<BotCharacterGenerator.Role, int> targets = RoleTargets(realm, cap);
        var actions = new List<PopulationAction>();
        int active = working.Count(IsActive);
        string? slip = null;

        while (active > cap)
        {
            PopulationBotState? candidate = ChooseQuotaParkCandidate(working, targets, nowUtc);
            if (candidate == null)
            {
                slip = "cap slips (no parkable role above its quota)";
                break;
            }

            Replace(working, candidate with { Desired = ParkedState, DesiredReason = reason });
            actions.Add(new PopulationAction(candidate.BotId, PopulationActionKind.Park, candidate.PrimaryRole, reason));
            active--;
        }

        while (active < cap)
        {
            PopulationBotState? candidate = ChooseQuotaResumeCandidate(working, targets);
            if (candidate == null) break;
            Replace(working, candidate with { Desired = ActiveState, DesiredReason = "Auto resume" });
            actions.Add(new PopulationAction(candidate.BotId, PopulationActionKind.Resume,
                candidate.PrimaryRole, "Auto resume"));
            active++;
        }

        while (active == cap)
        {
            PopulationBotState? park = ChooseQuotaParkCandidate(working, targets, nowUtc);
            if (park == null) break;
            PopulationBotState? resume = ChooseQuotaResumeCandidate(working, targets);
            if (resume == null) break;
            Replace(working, park with { Desired = ParkedState, DesiredReason = reason });
            active--;
            actions.Add(new PopulationAction(park.BotId, PopulationActionKind.Park, park.PrimaryRole, reason));
            Replace(working, resume with { Desired = ActiveState, DesiredReason = "Auto resume" });
            active++;
            actions.Add(new PopulationAction(resume.BotId, PopulationActionKind.Resume,
                resume.PrimaryRole, "Auto resume"));
        }

        return new PopulationBandResult(actions, slip);
    }

    private static void Replace(List<PopulationBotState> states, PopulationBotState updated)
    {
        int index = states.FindIndex(state => state.BotId == updated.BotId);
        if (index >= 0) states[index] = updated;
    }

    private static int RoleRank(BotCharacterGenerator.Role role)
    {
        int index = Array.IndexOf(RolePriority, role);
        return index >= 0 ? index : RolePriority.Length;
    }

    /// <summary>The highest-level parked bot of the same primary role; ties go to the oldest; null leaves the slot empty.</summary>
    internal static PopulationBotState? ChooseHighestParked(BotCharacterGenerator.Role role,
        IEnumerable<PopulationBotState> band)
    {
        var candidates = band.Where(bot => bot.PrimaryRole == role && !bot.IsRetired &&
            IsParked(bot.Desired) && string.Equals(bot.Effective, ParkedState, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return candidates.Count == 0 ? null : candidates
            .OrderByDescending(bot => bot.Level)
            .ThenBy(bot => ParkedAtUtc(bot) ?? DateTime.MaxValue)
            .ThenBy(bot => bot.BotId)
            .First();
    }

    /// <summary>
    /// Owner 2026-12-21: the parked bots of one realm's band beyond <paramref name="maxParked"/>, to be deleted. The parked
    /// backlog grew by about 60 bots a day (898 at level 36 on 2026-12-21) because creation never stops and a band entrant at
    /// level 36 is parked. The kept ones are those <see cref="ChooseHighestParked"/> resumes first (highest level, then the
    /// longest parked); only bots the server has really parked and that are offline are deleted. Pure.
    /// </summary>
    internal static IReadOnlyList<PopulationBotState> ChooseExcessParked(IEnumerable<PopulationBotState> states,
        int realm, PopulationBand band, int maxParked)
    {
        var parked = states.Where(bot => bot.Realm == realm && bot.Band == band && !bot.IsRetired && IsParked(bot.Desired))
            .ToList();
        int excess = parked.Count - Math.Max(0, maxParked);
        if (excess <= 0) return Array.Empty<PopulationBotState>();
        return parked
            .Where(bot => !bot.IsOnline && string.Equals(bot.Effective, ParkedState, StringComparison.OrdinalIgnoreCase))
            .OrderBy(bot => bot.Level)
            .ThenByDescending(bot => ParkedAtUtc(bot) ?? DateTime.MaxValue)
            .ThenByDescending(bot => bot.BotId)
            .Take(excess)
            .ToList();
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

internal sealed record PopulationBandResult(IReadOnlyList<PopulationAction> Actions, string? Slip);
