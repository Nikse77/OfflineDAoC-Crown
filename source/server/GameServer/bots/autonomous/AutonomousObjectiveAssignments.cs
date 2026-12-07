using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OfflineDaoc.Configuration;

namespace DOL.GS;

/// <summary>
/// Owns durable population work allocation.  A bot's displayed activity is not
/// authority: this record is the source of truth across reloads and is consumed
/// by both PvE and RvR matchmaking.
/// </summary>
public enum eAutonomousObjectiveKind
{
    SoloPve,
    GroupPve,
    RvR,
    // Roam and siege inside the battleground of the bot's level bracket (levels 15-49).
    Battleground,
}

public enum eAutonomousPveCompletionMode
{
    Time,
    Kills,
}

public static class AutonomousObjectiveAssignments
{
    private static readonly DOL.Logging.Logger Log = DOL.Logging.LoggerManager.Create(typeof(AutonomousObjectiveAssignments));
    private static readonly LogRateLimiter FallbackLog = new();
    // Owner 2026-11-22: a per-bot fallback is a handled diagnostic, not a warning, and repeats at most once per window.
    private const long MatchmakingDiagnosticWindowMilliseconds = 60 * 60_000;
    private const long BetweenTaskDiagnosticWindowMilliseconds = 10 * 60_000;
    private const long RebalanceIntervalMilliseconds = 60_000;
    /// <summary>Maximum free-bot BG entries one allocation pass may add for one realm/band.
    /// The battleground no longer pulls from PvE groups; the cap only limits the travel burst.</summary>
    public const int MaximumBattlegroundEntriesPerPass = 8;
    /// <summary>Maximum free bots whose due service may start in one allocation pass.</summary>
    public const int MaximumPriorityServicesPerPass = 8;
    /// <summary>Shared reason for the no-teleporter fallback: the caller and EndBattlegroundTour must match.</summary>
    public const string NoRealmTeleporterReason = "No realm teleporter could be reached for the battlegrounds";
    // Owner 2026-10-31: a level-50 bot that does RvR stays in its group for 120 to 180 minutes at random (it was 45 to 120),
    // then it may do other things (the between-task services, up to MaximumBetweenTaskDuration) and must find another group.
    public static readonly TimeSpan MinimumRvrTenure = TimeSpan.FromMinutes(120);
    public static readonly TimeSpan MaximumRvrTenure = TimeSpan.FromMinutes(180);
    public static readonly TimeSpan MinimumPveTenure = TimeSpan.FromMinutes(45);
    public static readonly TimeSpan MaximumPveTenure = TimeSpan.FromMinutes(120);
    public static readonly TimeSpan GroupMatchmakingTimeout = TimeSpan.FromMinutes(20);
    private const string BetweenTasksPrefix = "between-pve-services-";
    public const string PveCompletionRequired = "awaiting-completed-pve-task";
    public static readonly TimeSpan MaximumBetweenTaskDuration = TimeSpan.FromMinutes(30);
    private static readonly object Sync = new();
    private static readonly ConcurrentDictionary<long, (string Assignment, long StartedTick)> GroupWaits = new();
    private static long _nextRebalanceTick;
    private static long _epoch;

    public readonly record struct Allocation(int SoloPve, int GroupPve, int RvR, int Battlegrounds = 0);
    public readonly record struct BetweenTaskPlan(bool Train, bool Unload);

    public static BetweenTaskPlan RollBetweenTaskPlan(bool canSpendPoints, bool backpackFull, double trainRoll, double unloadRoll) =>
        new(canSpendPoints && trainRoll >= 0 && trainRoll < 0.90,
            backpackFull && unloadRoll >= 0 && unloadRoll < 0.95);

    public static eAutonomousObjectiveKind KindFor(GameBot bot) =>
        Parse(bot?.PersistentRecord?.ObjectiveKind);

    public static eAutonomousObjectiveKind Parse(string value) =>
        Enum.TryParse(value, true, out eAutonomousObjectiveKind result) ? result : eAutonomousObjectiveKind.SoloPve;

    public static bool Is(GameBot bot, eAutonomousObjectiveKind kind) => KindFor(bot) == kind;

    public static TimeSpan RollRvrTenure(Random random = null)
    {
        random ??= Random.Shared;
        return TimeSpan.FromMinutes(random.Next((int)MinimumRvrTenure.TotalMinutes, (int)MaximumRvrTenure.TotalMinutes + 1));
    }

    public static TimeSpan RollPveTenure(Random random = null)
    {
        random ??= Random.Shared;
        return TimeSpan.FromMinutes(random.Next((int)MinimumPveTenure.TotalMinutes, (int)MaximumPveTenure.TotalMinutes + 1));
    }

    public static eAutonomousPveCompletionMode RollSoloPveCompletionMode(Random random = null)
    {
        return eAutonomousPveCompletionMode.Time;
    }

    public static bool HasActivePveAssignment(OfflineWorldBotRecord record, DateTime utcNow)
    {
        if (record == null || string.IsNullOrWhiteSpace(record.ObjectiveAssignmentId))
            return false;
        eAutonomousObjectiveKind kind = Parse(record.ObjectiveKind);
        if (kind == eAutonomousObjectiveKind.RvR)
            return false;
        // Old persisted "Kills" records are also deadline-only. Real kill/XP
        // accounting remains in the normal server rules, never a task quota.
        return !IsBetweenPveTasks(record) &&
               DateTime.TryParse(record.ObjectiveExpiresUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime expiresUtc) &&
               expiresUtc.ToUniversalTime() > utcNow.ToUniversalTime();
    }

    public static void RecordPveKill(GameBot bot)
    {
        OfflineWorldBotRecord record = bot?.PersistentRecord;
        if (record == null || Parse(record.ObjectiveKind) == eAutonomousObjectiveKind.RvR)
            return;

        // Diagnostic count only; cannot finish or shorten a task.
        record.ObjectivePveKills++;
        bot.MarkAutonomousStateDirty();
        AutonomousCampDangerBench.RecordKill(record.CurrentCampId);
    }

    public static bool HasActiveRvrTenure(OfflineWorldBotRecord record, DateTime utcNow)
    {
        return record != null && Parse(record.ObjectiveKind) == eAutonomousObjectiveKind.RvR &&
               DateTime.TryParse(record.ObjectiveExpiresUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime expiresUtc) &&
               expiresUtc.ToUniversalTime() > utcNow.ToUniversalTime();
    }

    public static bool NormalizeLegacyTimedAssignment(OfflineWorldBotRecord record, DateTime utcNow)
    {
        if (record == null || string.IsNullOrWhiteSpace(record.ObjectiveAssignmentId) || IsBetweenPveTasks(record))
            return false;
        bool changed = false;
        if (Parse(record.ObjectiveKind) != eAutonomousObjectiveKind.RvR && record.ObjectivePveMode != "Time")
        {
            record.ObjectivePveMode = "Time";
            changed = true;
        }
        if (record.ObjectivePveKillTarget != 0) { record.ObjectivePveKillTarget = 0; changed = true; }
        if (!DateTime.TryParse(record.ObjectiveAssignedUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime assigned))
        {
            assigned = utcNow;
            record.ObjectiveAssignedUtc = assigned.ToString("O");
            changed = true;
        }
        bool validExpiry = DateTime.TryParse(record.ObjectiveExpiresUtc, null,
            System.Globalization.DateTimeStyles.RoundtripKind, out DateTime expiry);
        double duration = validExpiry ? (expiry.ToUniversalTime() - assigned.ToUniversalTime()).TotalMinutes : 45;
        // An RvR tenure may last up to MaximumRvrTenure; the other timed assignments keep their 120-minute ceiling.
        double ceiling = Parse(record.ObjectiveKind) == eAutonomousObjectiveKind.RvR ? MaximumRvrTenure.TotalMinutes : 120;
        if (!validExpiry || duration < 45 || duration > ceiling)
        {
            record.ObjectiveExpiresUtc = assigned.ToUniversalTime().AddMinutes(Math.Clamp(duration, 45, ceiling)).ToString("O");
            changed = true;
        }
        return changed;
    }

    public static bool IsRvrEligible(OfflineWorldBotRecord record, DateTime utcNow)
    {
        if (AutonomousBotGoalPolicy.IsConfigured)
            return record == null || AutonomousBotGoalPolicy.Settings.ForLevel(record.Level).RvR > 0;
        if (record?.ObjectiveRvrEligibleUtc == PveCompletionRequired) return false;
        return record == null || string.IsNullOrWhiteSpace(record.ObjectiveRvrEligibleUtc) ||
               !DateTime.TryParse(record.ObjectiveRvrEligibleUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime eligibleUtc) ||
               eligibleUtc.ToUniversalTime() <= utcNow.ToUniversalTime();
    }

    /// <summary>Selects only PvE work, retaining the current bucket's solo/group balance.</summary>
    public static eAutonomousObjectiveKind ChoosePveObjective(Allocation target, int assignedSolo, int assignedGroup, Random random = null)
    {
        random ??= Random.Shared;
        int soloNeeded = Math.Max(0, target.SoloPve - assignedSolo);
        int groupNeeded = Math.Max(0, target.GroupPve - assignedGroup);
        if (soloNeeded + groupNeeded == 0)
        {
            if (target.SoloPve + target.GroupPve == 0) return eAutonomousObjectiveKind.RvR;
            return random.Next(target.SoloPve + target.GroupPve) < target.SoloPve
                ? eAutonomousObjectiveKind.SoloPve : eAutonomousObjectiveKind.GroupPve;
        }
        return random.Next(soloNeeded + groupNeeded) < soloNeeded ? eAutonomousObjectiveKind.SoloPve : eAutonomousObjectiveKind.GroupPve;
    }

    /// <summary>
    /// Returns exact integer targets for one goal band (0 for levels 1–14, then 15, 20, 25, 30, 36, 50).
    /// The battleground value is a fixed count (bounded by the band population), not a percentage.
    /// </summary>
    public static Allocation TargetForPopulation(int count, int band)
    {
        var weights = AutonomousBotGoalPolicy.Settings.ForBand(band);
        count = Math.Max(0, count);
        int battlegrounds = Math.Clamp(weights.Battlegrounds, 0, count);
        Allocation pve = Allocate(count - battlegrounds, weights.SoloPve / 100d, weights.GroupPve / 100d, weights.RvR / 100d);
        return pve with { Battlegrounds = battlegrounds };
    }

    /// <summary>
    /// Battleground slots can only go to bots whose level fits a bracket (levels 15-49);
    /// the share the rest of the band can't use is handed back to solo/group PvE in their ratio.
    /// </summary>
    public static Allocation LimitBattlegrounds(Allocation target, int eligible)
    {
        int surplus = target.Battlegrounds - Math.Clamp(eligible, 0, target.Battlegrounds);
        if (surplus <= 0) return target;
        int pve = target.SoloPve + target.GroupPve;
        int toSolo = pve == 0 ? surplus : (int)Math.Round(surplus * (double)target.SoloPve / pve);
        return target with { SoloPve = target.SoloPve + toSolo, GroupPve = target.GroupPve + surplus - toSolo,
            Battlegrounds = target.Battlegrounds - surplus };
    }

    /// <summary>How many BG slots one pass may fill, bounded by the entry ramp.</summary>
    public static int BattlegroundFillRoom(int target, int current) =>
        Math.Clamp(target - current, 0, MaximumBattlegroundEntriesPerPass);

    /// <summary>True while a realm/band is below its fixed battleground cap.</summary>
    public static bool ShouldReenterBattleground(int current, int target) => current < target;

    public static bool CanTakeBattleground(GameBot bot) =>
        bot != null && AutonomousBotGoalPolicy.Allows(bot.Level, eAutonomousObjectiveKind.Battleground);

    /// <summary>
    /// True when the bot's realm/band still has room under the fixed battleground cap.
    /// Used when a tour ends: the bot starts another BG tour instead of going to PvE.
    /// </summary>
    public static bool BattlegroundBelowCap(GameBot bot)
    {
        if (bot?.PersistentRecord == null || !CanTakeBattleground(bot))
            return false;

        int band = BotGoalSettings.BandForLevel(bot.Level);
        // The whole live band counts, including bots in a between-task service: they are
        // still population and will return to the allocator. The ending bot is included too.
        GameBot[] sameBand = AutonomousBotRegistry.Snapshot()
            .Where(candidate => candidate != null && candidate.IsAutonomousWorldBot &&
                !candidate.IsTemporaryGroupHelper && !candidate.IsPlayerLedGroup &&
                candidate.PersistentRecord != null && candidate.Realm == bot.Realm &&
                BotGoalSettings.BandForLevel(candidate.Level) == band)
            .ToArray();

        if (sameBand.Length == 0)
            return false;

        // The cap is the Bot Goals parameter, bounded by the band population.
        int target = Math.Min(AutonomousBotGoalPolicy.Settings.ForBand(band).Battlegrounds, sameBand.Length);
        // The ending bot is still counted as Battleground here; excluding it answers the real
        // question: after it leaves, is there a slot for it to start another tour?
        int current = sameBand.Count(candidate => candidate != bot && Is(candidate, eAutonomousObjectiveKind.Battleground));
        return ShouldReenterBattleground(current, target);
    }

    /// <summary>Training, unload/sell or dye is due: the bot must service before a new BG tour.
    /// The optional town downtime is deliberately excluded; it does not block the battleground.</summary>
    public static bool NeedsPriorityService(GameBot bot) =>
        bot != null && (bot.HasSpendableAutonomousTrainingPoints ||
                        AutonomousBotEconomy.IsBackpackNearlyFull(bot) ||
                        AutonomousBotDyeing.NeedsTrip(bot));

    /// <summary>Owner 2026-12-01: town downtime for the 36–49 PvE band and level 50; none below 36.</summary>
    public static bool TownDowntimeAllowed(int level) => level >= 36;

    /// <summary>
    /// True when a higher-level, ready bot of the same realm/band can take the slot: the ending
    /// veteran yields instead of re-entering. "Ready" means the same free-only availability rules
    /// as the pre-fill (alive, not in combat, not servicing, not RvR, not in a group).
    /// </summary>
    public static bool ShouldYieldBattlegroundSlot(GameBot bot)
    {
        if (bot?.PersistentRecord == null || !CanTakeBattleground(bot))
            return false;

        int band = BotGoalSettings.BandForLevel(bot.Level);
        DateTime utcNow = DateTime.UtcNow;
        foreach (GameBot candidate in AutonomousBotRegistry.Snapshot())
        {
            if (candidate == null || candidate == bot || !candidate.IsAutonomousWorldBot ||
                candidate.IsTemporaryGroupHelper || candidate.IsPlayerLedGroup ||
                candidate.PersistentRecord == null || candidate.Realm != bot.Realm ||
                BotGoalSettings.BandForLevel(candidate.Level) != band ||
                candidate.Level <= bot.Level ||
                !candidate.IsAlive || candidate.InCombat ||
                !CanTakeBattleground(candidate) ||
                Is(candidate, eAutonomousObjectiveKind.Battleground) ||
                Is(candidate, eAutonomousObjectiveKind.RvR) ||
                HasActiveRvrTenure(candidate.PersistentRecord, utcNow) ||
                IsBetweenPveTasks(candidate.PersistentRecord) ||
                NeedsPriorityService(candidate) ||
                candidate.Group != null)
                continue;
            return true;
        }
        return false;
    }

    /// <summary>Owner 2026-12-04: a battleground tour that expired while the bot still serves the same
    /// battleground is renewed in place. A due service or a slot yield still ends the tour and takes the
    /// member out of the party, because the bot must leave the field for it.</summary>
    public static bool ShouldRenewBattlegroundInPlace(bool betweenTasks, bool priorityService, bool yieldSlot) =>
        !betweenTasks && !priorityService && !yieldSlot;

    /// <summary>Owner 2026-12-04: extends the current battleground tenure without ending the tour. The squad
    /// keeps the member instead of removing it and re-adding it on the next formation pass.</summary>
    public static bool RenewBattlegroundTenure(GameBot bot)
    {
        OfflineWorldBotRecord record = bot?.PersistentRecord;
        if (record == null || Parse(record.ObjectiveKind) != eAutonomousObjectiveKind.Battleground)
            return false;
        DateTime now = DateTime.UtcNow;
        if (string.IsNullOrWhiteSpace(record.ObjectiveAssignmentId))
            record.ObjectiveAssignmentId =
                $"{GlobalConstants.RealmToName(bot.Realm).ToLowerInvariant()}-{BotGoalSettings.BandForLevel(bot.Level)}-{GameLoop.GameLoopTime}-{eAutonomousObjectiveKind.Battleground}";
        record.ObjectiveAssignedUtc = now.ToString("O");
        record.ObjectiveExpiresUtc = now.Add(RollPveTenure()).ToString("O");
        record.ObjectivePveMode = eAutonomousPveCompletionMode.Time.ToString();
        record.ObjectivePveKills = 0;
        record.ObjectivePveKillTarget = 0;
        record.ObjectiveProgress = $"Battleground tour ends {record.ObjectiveExpiresUtc}";
        bot.MarkAutonomousStateDirty();
        AutonomousBotStatusPersistence.Queue(bot);
        return true;
    }

    /// <summary>
    /// True while a free, ready bot must wait for the battleground allocator instead of joining
    /// a PvE party. The group coordinator uses this to keep the free pool available for BG; the
    /// allocator then assigns BG, PvE or a due service and the bot can group normally.
    /// </summary>
    public static bool ShouldHoldFreeBotForAllocator(GameBot bot,
        IReadOnlyDictionary<(eRealm Realm, int Band), int> battlegroundCounts)
    {
        if (bot?.PersistentRecord == null || bot.Group != null || !bot.IsAutonomousWorldBot ||
            bot.IsTemporaryGroupHelper || bot.IsPlayerLedGroup)
            return false;

        OfflineWorldBotRecord record = bot.PersistentRecord;
        DateTime utcNow = DateTime.UtcNow;
        if (Is(bot, eAutonomousObjectiveKind.Battleground) ||
            Is(bot, eAutonomousObjectiveKind.RvR) ||
            HasActiveRvrTenure(record, utcNow) ||
            IsBetweenPveTasks(record))
            return false;

        // A due training/unload/dye service must be started by the allocator, not delayed by a party.
        if (NeedsPriorityService(bot) && !IsRvrEligible(record, utcNow))
            return true;

        if (!CanTakeBattleground(bot))
            return false;

        int band = BotGoalSettings.BandForLevel(bot.Level);
        int cap = AutonomousBotGoalPolicy.Settings.ForBand(band).Battlegrounds;
        int current = battlegroundCounts != null &&
                      battlegroundCounts.TryGetValue((bot.Realm, band), out int count) ? count : 0;
        return current < cap;
    }

    private static Allocation Allocate(int count, double soloWeight, double groupWeight, double rvrWeight, double battlegroundWeight = 0)
    {
        count = Math.Max(0, count);
        double[] desired = { count * soloWeight, count * groupWeight, count * rvrWeight, count * battlegroundWeight };
        int[] target = desired.Select(value => (int)Math.Floor(value)).ToArray();
        foreach (int index in Enumerable.Range(0, target.Length)
                     .OrderByDescending(index => desired[index] - target[index])
                     .ThenBy(index => index)
                     .Take(count - target.Sum()))
            target[index]++;
        return new Allocation(target[0], target[1], target[2], target[3]);
    }

    /// <summary>
    /// Rebalances by realm and level band. A stable allocation lives for one
    /// minute (and is persisted), avoiding per-think thrash while distributing
    /// all valid members without travel, density, or class preference.
    /// </summary>
    public static void ReconcileIfDue()
    {
        // This method is called by every active bot's group pulse. The old
        // implementation took the global lock and rebuilt the full roster
        // before checking its seven-minute timer, turning population growth
        // into O(N^2) work. The lock-free gate makes non-due calls constant
        // time; the inner gate prevents two due callers from duplicating work.
        long nowTick = GameLoop.GameLoopTime;
        if (nowTick < Interlocked.Read(ref _nextRebalanceTick))
            return;

        lock (Sync)
        {
            nowTick = GameLoop.GameLoopTime;
            if (nowTick < _nextRebalanceTick)
                return;

            DateTime utcNow = DateTime.UtcNow;
            GameBot[] roster = AutonomousBotRegistry.Snapshot()
                .Where(bot => bot.IsAutonomousWorldBot && !bot.IsTemporaryGroupHelper && !bot.IsPlayerLedGroup &&
                              bot.PersistentRecord != null)
                .ToArray();
            // The existing one-minute pass is also a backstop for a service bot
            // whose own movement/maintenance branch is delayed. No new timer.
            foreach (GameBot bot in roster.Where(BetweenTaskServiceExpired))
                CompleteBetweenTaskServices(bot);
            // Owner 2026-11-12: a level-50 bot made by the dashboard has trained nothing; it goes to its class trainer before its
            // first objective (RvR, with the goal settings), not after its first two or three hours of it.
            foreach (GameBot bot in roster.Where(candidate => NeedsFirstTraining(candidate)).ToArray())
                TryBeginFirstTraining(bot);
            roster = roster.Where(bot => !IsBetweenPveTasks(bot)).ToArray();
            // Group/warband deadlines belong to the coordinator, not individual
            // members' old allocation timestamps. Snapshot once per allocation pass.
            var groupOwned = roster.Where(bot => bot.Group != null &&
                !bot.Group.GetMembersInTheGroup().Any(member => member is GamePlayer)).ToHashSet();
            foreach (GameBot bot in roster.Where(bot => !groupOwned.Contains(bot)))
                if (NormalizeLegacyTimedAssignment(bot.PersistentRecord, utcNow))
                {
                    bot.MarkAutonomousStateDirty();
                    AutonomousBotStatusPersistence.Queue(bot);
                }
            GameBot[] expiredRvr = roster.Where(bot => Parse(bot.PersistentRecord.ObjectiveKind) == eAutonomousObjectiveKind.RvR &&
                                                       !string.IsNullOrWhiteSpace(bot.PersistentRecord.ObjectiveAssignmentId) &&
                                                       !groupOwned.Contains(bot) &&
                                                       !HasActiveRvrTenure(bot.PersistentRecord, utcNow))
                .ToArray();
            foreach (GameBot bot in expiredRvr)
            {
                // Solo roaming retains its own clock. Warbands expire together.
                BeginPveIntermission(bot);
            }
            GameBot[] completedPve = roster.Where(bot => Parse(bot.PersistentRecord.ObjectiveKind) != eAutonomousObjectiveKind.RvR &&
                                                          !IsBetweenPveTasks(bot) &&
                                                          !groupOwned.Contains(bot) &&
                                                          !string.IsNullOrWhiteSpace(bot.PersistentRecord.ObjectiveAssignmentId) &&
                                                          !HasActivePveAssignment(bot.PersistentRecord, utcNow))
                .ToArray();
            foreach (GameBot bot in completedPve)
            {
                MarkPveTaskCompleted(bot);
                if (TryBeginBetweenTaskServices(bot, priorityOnly: true))
                    continue;
                if (TryBeginBetweenTaskServices(bot))
                    continue;
                bot.PersistentRecord.ObjectiveAssignmentId = string.Empty;
                bot.PersistentRecord.CurrentCampId = string.Empty;
                bot.PersistentRecord.TargetName = string.Empty;
                bot.PersistentRecord.TravelDestination = string.Empty;
                bot.MarkAutonomousStateDirty();
            }
            // Owner 2026-12-01: a free bot with a due training/unload/dye service starts it
            // now, even mid-solo-task. Combat waits for the next pass; at most eight services
            // start per pass. Grouped bots keep the group task boundary; BG and RvR are untouched.
            int priorityServicesStarted = 0;
            foreach (GameBot bot in roster)
            {
                if (priorityServicesStarted >= MaximumPriorityServicesPerPass)
                    break;
                if (bot.Group != null || bot.InCombat || !NeedsPriorityService(bot) ||
                    Is(bot, eAutonomousObjectiveKind.Battleground) ||
                    Is(bot, eAutonomousObjectiveKind.RvR) ||
                    IsRvrEligible(bot.PersistentRecord, utcNow) ||
                    HasActiveRvrTenure(bot.PersistentRecord, utcNow))
                    continue;
                if (TryBeginBetweenTaskServices(bot, priorityOnly: true))
                    priorityServicesStarted++;
            }
            _epoch++;
            Interlocked.Exchange(ref _nextRebalanceTick, nowTick + RebalanceIntervalMilliseconds);
            foreach (IGrouping<(eRealm Realm, int Band), GameBot> bucket in roster.GroupBy(bot =>
                         (bot.Realm, BotGoalSettings.BandForLevel(bot.Level))))
            {
                GameBot[] members = bucket.Where(bot => !IsBetweenPveTasks(bot)).ToArray();
                // Fisher-Yates, rather than a scored ordering: among the legal
                // realm/level bucket every bot has equal selection probability.
                for (int index = members.Length - 1; index > 0; index--)
                {
                    int other = Random.Shared.Next(index + 1);
                    (members[index], members[other]) = (members[other], members[index]);
                }

                Allocation target = TargetForPopulation(members.Length, bucket.Key.Band);
                target = LimitBattlegrounds(target, members.Count(CanTakeBattleground));

                // Owner 2026-12-01: the cap comes from Bot Goals (a count per realm in every
                // battleground), not from a probability. Fill it before PvE; the ramp bounds
                // the churn. The effective target is also bounded by the band population.
                int battlegroundCap = AutonomousBotGoalPolicy.Settings.ForBand(bucket.Key.Band).Battlegrounds;
                int battlegroundTarget = target.Battlegrounds;
                int battlegroundCount = members.Count(bot => Is(bot, eAutonomousObjectiveKind.Battleground));
                int battlegroundAdded = 0;
                int battlegroundRoom = BattlegroundFillRoom(battlegroundTarget, battlegroundCount);

                if (battlegroundTarget > battlegroundCount && battlegroundRoom > 0)
                {
                    GameBot[] candidates = members
                        .Where(bot => !Is(bot, eAutonomousObjectiveKind.Battleground) &&
                                      // Never take a live RvR tour or an RvR party member.
                                      !Is(bot, eAutonomousObjectiveKind.RvR) &&
                                      !HasActiveRvrTenure(bot.PersistentRecord, utcNow) &&
                                      CanTakeBattleground(bot) &&
                                      !bot.IsTemporaryGroupHelper &&
                                      !bot.IsPlayerLedGroup &&
                                      // Owner 2026-12-01: an ongoing fight is not interrupted and a due
                                      // training/unload/dye service outranks a new battleground tour.
                                      !bot.InCombat && bot.IsAlive &&
                                      !NeedsPriorityService(bot) &&
                                      !IsBetweenPveTasks(bot.PersistentRecord) &&
                                      // Free-only: a PvE group is never touched or disbanded.
                                      bot.Group == null)
                        // Owner 2026-12-01: among the ready bots, the highest level of the band goes first.
                        .OrderByDescending(bot => bot.Level)
                        // A bot with no live task leaves nothing unfinished; active PvE comes after it.
                        .ThenBy(bot => HasActivePveAssignment(bot.PersistentRecord, utcNow) ? 1 : 0)
                        .ThenBy(bot => IsPartyCore(bot) ? 1 : 0)
                        .ThenBy(bot => Is(bot, eAutonomousObjectiveKind.SoloPve) ? 0 : 1)
                        .ThenBy(bot => bot.DatabaseID)
                        .Take(battlegroundRoom)
                        .ToArray();

                    foreach (GameBot bot in candidates)
                    {
                        // The free pool can change during the pass (a player invite, combat, a due
                        // service): re-check the live state and skip without using room.
                        if (IsBetweenPveTasks(bot.PersistentRecord) ||
                            !CanTakeBattleground(bot) ||
                            Is(bot, eAutonomousObjectiveKind.Battleground) ||
                            Is(bot, eAutonomousObjectiveKind.RvR) ||
                            HasActiveRvrTenure(bot.PersistentRecord, utcNow) ||
                            !bot.IsAlive || bot.InCombat ||
                            NeedsPriorityService(bot) ||
                            bot.IsTemporaryGroupHelper || bot.IsPlayerLedGroup ||
                            bot.Group != null)
                            continue;

                        bot.StopMovingOnPath();
                        bot.StopMoving();
                        bot.StopCurrentSpellcast();
                        bot.attackComponent.StopAttack();
                        bot.TargetObject = null;

                        Assign(bot, eAutonomousObjectiveKind.Battleground, bucket.Key, ++_epoch);
                        bot.PersistentRecord.CurrentCampId = string.Empty;
                        bot.PersistentRecord.TargetName = string.Empty;
                        bot.PersistentRecord.TravelDestination = string.Empty;
                        bot.MarkAutonomousStateDirty();

                        battlegroundCount++;
                        battlegroundAdded++;
                        battlegroundRoom--;
                    }
                }

                int currentRvr = members.Count(bot => Is(bot, eAutonomousObjectiveKind.RvR));
                int groupInQueue = members.Count(bot => Is(bot, eAutonomousObjectiveKind.GroupPve));
                int coreInQueue = members.Count(bot => Is(bot, eAutonomousObjectiveKind.GroupPve) && IsPartyCore(bot));
                foreach (GameBot bot in members.Where(bot => bot.Group == null &&
                             Is(bot, eAutonomousObjectiveKind.GroupPve) &&
                             GroupMatchmakingTimedOutOnline(bot)).ToArray())
                {
                    bool useRvr = IsRvrEligible(bot.PersistentRecord, utcNow) && currentRvr < target.RvR;
                    eAutonomousObjectiveKind fallback = useRvr
                        ? eAutonomousObjectiveKind.RvR : eAutonomousObjectiveKind.SoloPve;
                    if (AutonomousBotGoalPolicy.IsConfigured)
                    {
                        var weights = AutonomousBotGoalPolicy.Settings.ForLevel(bot.Level);
                        if (!weights.Allows((int)fallback))
                            fallback = AutonomousBotGoalPolicy.Choose(bot.Level, excludeGroup: true);
                    }
                    if (useRvr) currentRvr++;
                    // 2026-10-28: solo held about half of all bots (the weights say a tenth), and with it 28 of 68 Albion healers,
                    // 25 of 67 Midgard and 29 of 62 Hibernian: a tank or a healer that times out stays in the group queue (it
                    // grinds alone while it waits, as everyone does) unless the queue already holds the cap of them.
                    bool isCore = IsPartyCore(bot);
                    if (fallback == eAutonomousObjectiveKind.SoloPve && isCore && AutonomousBotGoalPolicy.GroupsAllowed(bot.Level) &&
                        (!AutonomousBotGoalPolicy.IsConfigured ||
                         AutonomousBotGoalPolicy.Settings.ForLevel(bot.Level).Allows((int)eAutonomousObjectiveKind.GroupPve)) &&
                        ShouldKeepCoreInQueue(coreInQueue, groupInQueue))
                        fallback = eAutonomousObjectiveKind.GroupPve;
                    if (fallback != eAutonomousObjectiveKind.GroupPve)
                    {
                        groupInQueue--;
                        if (isCore) coreInQueue--;
                    }
                    if (FallbackLog.Allow($"matchmaking:{bot.DatabaseID}", GameLoop.GameLoopTime,
                            MatchmakingDiagnosticWindowMilliseconds, out int suppressed))
                        Log.Info($"AUTONOMOUS_GROUP_MATCHMAKING_TIMEOUT bot=\"{bot.Name}\" id={bot.DatabaseID} " +
                                 $"realm={GlobalConstants.RealmToName(bot.Realm)} level={bot.Level} waitedMinutes=20 fallback={fallback}" +
                                 LogRateLimiter.SuppressedSuffix(suppressed));
                    Assign(bot, fallback, bucket.Key, ++_epoch);
                    bot.PersistentRecord.CurrentCampId = string.Empty;
                    bot.PersistentRecord.TargetName = string.Empty;
                    bot.PersistentRecord.TravelDestination = string.Empty;
                    bot.PersistentRecord.ObjectivePhase =
                        fallback == eAutonomousObjectiveKind.GroupPve
                            ? isCore ? "Tank or healer: no complete role roster yet; keeping its place in the group queue for another 20 minutes"
                                : "Group-only setting: no complete role roster yet; restarting the 20-minute queue"
                            : $"No complete eight-member role roster formed within 20 minutes; assigned {fallback}";
                    bot.MarkAutonomousStateDirty();
                    AutonomousBotStatusPersistence.Queue(bot);
                }
                // A live RvR tour is per bot and is never disturbed by the
                // shared seven-minute allocator. It continues through reloads
                // because its expiry is held by the persistent record.
                GameBot[] lockedRvr = members.Where(bot => HasActiveRvrTenure(bot.PersistentRecord, utcNow) ||
                    groupOwned.Contains(bot) && Is(bot, eAutonomousObjectiveKind.RvR)).ToArray();
                GameBot[] lockedPve = members.Where(bot => !IsBetweenPveTasks(bot.PersistentRecord) &&
                    (HasActivePveAssignment(bot.PersistentRecord, utcNow) ||
                     groupOwned.Contains(bot) && !Is(bot, eAutonomousObjectiveKind.RvR))).ToArray();
                int assignedSolo = lockedPve.Count(bot => Parse(bot.PersistentRecord.ObjectiveKind) == eAutonomousObjectiveKind.SoloPve);
                int assignedGroup = lockedPve.Count(bot => Parse(bot.PersistentRecord.ObjectiveKind) == eAutonomousObjectiveKind.GroupPve);
                int assignedBattleground = lockedPve.Count(bot => Parse(bot.PersistentRecord.ObjectiveKind) == eAutonomousObjectiveKind.Battleground);
                int assignedCoreInGroup = lockedPve.Count(bot => Parse(bot.PersistentRecord.ObjectiveKind) == eAutonomousObjectiveKind.GroupPve &&
                                                                 IsPartyCore(bot));
                int assignedRvr = lockedRvr.Length;
                // A tank or a healer drawn for a solo slot takes a group slot instead while the group slots hold fewer of them
                // than a party needs; the solo slot stays open for the next bot (an attacker).
                eAutonomousObjectiveKind KeepCoreOutOfSolo(GameBot bot, eAutonomousObjectiveKind kind) =>
                    kind == eAutonomousObjectiveKind.SoloPve && IsPartyCore(bot) && AutonomousBotGoalPolicy.GroupsAllowed(bot.Level) &&
                    (!AutonomousBotGoalPolicy.IsConfigured ||
                     AutonomousBotGoalPolicy.Settings.ForLevel(bot.Level).Allows((int)eAutonomousObjectiveKind.GroupPve)) &&
                    ShouldKeepCoreOutOfSolo(target.GroupPve - assignedGroup, assignedCoreInGroup, target.GroupPve)
                        ? eAutonomousObjectiveKind.GroupPve : kind;
                // The battleground has first claim: fill its cap before any PvE roll.
                // battlegroundRoom carries the ramp left by the pre-fill into this loop.
                bool TakesBattleground(GameBot bot) =>
                    battlegroundRoom > 0 && assignedBattleground < target.Battlegrounds &&
                    CanTakeBattleground(bot) &&
                    bot.Group == null &&
                    !Is(bot, eAutonomousObjectiveKind.Battleground) &&
                    !Is(bot, eAutonomousObjectiveKind.RvR) &&
                    !bot.InCombat && bot.IsAlive &&
                    !NeedsPriorityService(bot) &&
                    !IsBetweenPveTasks(bot.PersistentRecord);
                foreach (GameBot bot in members.Where(bot => !groupOwned.Contains(bot) && !IsBetweenPveTasks(bot.PersistentRecord) &&
                                                              !HasActiveRvrTenure(bot.PersistentRecord, utcNow) &&
                                                              !HasActivePveAssignment(bot.PersistentRecord, utcNow) &&
                                                              !IsRvrEligible(bot.PersistentRecord, utcNow)))
                {
                    // Owner 2026-12-01: a free bot with a due training/unload/dye service starts it
                    // now instead of receiving a new PvE task. RvR-eligible bots are not in this loop.
                    if (NeedsPriorityService(bot) && TryBeginBetweenTaskServices(bot, priorityOnly: true))
                        continue;
                    eAutonomousObjectiveKind kind = TakesBattleground(bot)
                        ? eAutonomousObjectiveKind.Battleground
                        : ChoosePveObjective(target, assignedSolo, assignedGroup);
                    kind = SoloBelowGroupLevel(bot, kind);
                    kind = KeepCoreOutOfSolo(bot, kind);
                    if (kind == eAutonomousObjectiveKind.Battleground)
                    {
                        assignedBattleground++;
                        battlegroundRoom--;
                        battlegroundCount++;
                        battlegroundAdded++;
                    }
                    else if (kind == eAutonomousObjectiveKind.SoloPve)
                        assignedSolo++;
                    else
                    {
                        assignedGroup++;
                        if (IsPartyCore(bot)) assignedCoreInGroup++;
                    }
                    Assign(bot, kind, bucket.Key, _epoch);
                }

                foreach (GameBot bot in members.Where(bot => !groupOwned.Contains(bot) && !IsBetweenPveTasks(bot.PersistentRecord) &&
                                                              !HasActiveRvrTenure(bot.PersistentRecord, utcNow) &&
                                                              !HasActivePveAssignment(bot.PersistentRecord, utcNow) &&
                                                              IsRvrEligible(bot.PersistentRecord, utcNow)))
                {
                    eAutonomousObjectiveKind kind;
                    int rvrNeeded = Math.Max(0, target.RvR - assignedRvr);
                    int soloNeeded = Math.Max(0, target.SoloPve - assignedSolo);
                    int groupNeeded = Math.Max(0, target.GroupPve - assignedGroup);
                    if (rvrNeeded > 0 && Random.Shared.Next(rvrNeeded + soloNeeded + groupNeeded) < rvrNeeded)
                        kind = eAutonomousObjectiveKind.RvR;
                    else if (TakesBattleground(bot))
                        kind = eAutonomousObjectiveKind.Battleground;
                    else if (AutonomousBotGoalPolicy.IsConfigured && rvrNeeded + soloNeeded + groupNeeded == 0)
                        kind = AutonomousBotGoalPolicy.Choose(bot.Level);
                    else
                        kind = ChoosePveObjective(target, assignedSolo, assignedGroup);
                    kind = SoloBelowGroupLevel(bot, kind);
                    kind = KeepCoreOutOfSolo(bot, kind);

                    switch (kind)
                    {
                        case eAutonomousObjectiveKind.SoloPve: assignedSolo++; break;
                        case eAutonomousObjectiveKind.GroupPve:
                            assignedGroup++;
                            if (IsPartyCore(bot)) assignedCoreInGroup++;
                            break;
                        case eAutonomousObjectiveKind.RvR: assignedRvr++; break;
                        case eAutonomousObjectiveKind.Battleground:
                            assignedBattleground++;
                            battlegroundRoom--;
                            battlegroundCount++;
                            battlegroundAdded++;
                            break;
                    }
                    Assign(bot, kind, bucket.Key, _epoch);
                }

                if (battlegroundTarget > 0 && (battlegroundAdded > 0 || assignedBattleground < battlegroundTarget))
                {
                    string bgName = BattlegroundBrackets.ForLevel(bucket.Key.Band)?.Name ?? bucket.Key.Band.ToString();
                    Log.Info($"BG_QUOTA realm={GlobalConstants.RealmToName(bucket.Key.Realm)} bg=\"{bgName}\" band={bucket.Key.Band} cap={battlegroundCap} target={battlegroundTarget} actual={assignedBattleground} added={battlegroundAdded} population={members.Length}");
                }
            }
        }
    }

    /// <summary>The roles a party cannot do without: a tank or a healer (the classes that can fill those slots).</summary>
    public static bool IsPartyCoreClass(eCharacterClass characterClass) =>
        BotPartyRoles.CanFill(characterClass, BotPveGroupRole.Tank) || BotPartyRoles.CanFill(characterClass, BotPveGroupRole.Healer);

    private static bool IsPartyCore(GameBot bot) =>
        bot?.CharacterClass != null && IsPartyCoreClass((eCharacterClass)bot.CharacterClass.ID);

    /// <summary>Tanks and healers in the group slots are capped at this share: a party of five wants a tank and a healer for
    /// three attackers, so more than two fifths would only move the shortage to the attackers.</summary>
    public const double CoreShareOfGroupSlots = 0.4;

    public static int CoreLimitInGroupSlots(int groupSlots) => (int)Math.Ceiling(Math.Max(0, groupSlots) * CoreShareOfGroupSlots);

    /// <summary>A tank or healer whose queue time ran out stays in the group queue while the queue holds no more of them than the
    /// cap (the bot itself counts), instead of leaving for a solo task of 45 to 120 minutes.</summary>
    public static bool ShouldKeepCoreInQueue(int coreInQueue, int groupInQueue) =>
        coreInQueue <= CoreLimitInGroupSlots(groupInQueue);

    /// <summary>A tank or healer drawn for a solo slot goes to a group slot while there is one left and the group slots hold fewer
    /// of them than the cap.</summary>
    public static bool ShouldKeepCoreOutOfSolo(int groupSlotsLeft, int coreInGroup, int groupSlots) =>
        groupSlotsLeft > 0 && coreInGroup < CoreLimitInGroupSlots(groupSlots);

    // Counted as solo here so the band's group share goes to bots that may group.
    private static eAutonomousObjectiveKind SoloBelowGroupLevel(GameBot bot, eAutonomousObjectiveKind kind) =>
        kind == eAutonomousObjectiveKind.GroupPve && !AutonomousBotGoalPolicy.GroupsAllowed(bot.Level)
            ? eAutonomousObjectiveKind.SoloPve : kind;

    private static void BeginPveIntermission(GameBot bot)
    {
        OfflineWorldBotRecord record = bot.PersistentRecord;
        record.ObjectiveExpiresUtc = string.Empty;
        record.ObjectivePveMode = string.Empty;
        record.ObjectivePveKillTarget = 0;
        record.ObjectivePveKills = 0;
        record.ObjectiveRvrEligibleUtc = AutonomousBotGoalPolicy.IsConfigured ? string.Empty : PveCompletionRequired;
        record.ObjectiveAssignmentId = string.Empty;
        record.ObjectivePhase = "Returning to PvE after frontier tour";
        record.CurrentCampId = string.Empty;
        record.TargetName = string.Empty;
        record.TravelDestination = string.Empty;
        record.ObjectiveProgress = "Frontier tenure complete; choosing a PvE objective";
        TryBeginBetweenTaskServices(bot);
        bot.MarkAutonomousStateDirty();
        AutonomousBotStatusPersistence.Queue(bot);
    }

    public static void BeginSoloAfterGroupTask(GameBot bot, string reason)
    {
        if (bot?.IsAutonomousWorldBot != true || bot.IsTemporaryGroupHelper || bot.Group != null || bot.PersistentRecord == null)
            return;
        // Owner 2026-11-03: "quando un bot rvr esce da un gruppo ... ritorni nello stato in cui è appena dopo il login".
        // The bot holds no party here, so it must not keep waiting at a frontier portal for a leader that can no longer
        // come for it, nor carry the force id of a party that no longer exists. Every exit from a group funnels through
        // this call, and the guard above is exactly the "no party" condition.
        AutonomousBotGroupCoordinator.ResetRvrAfterGroupExit(bot, reason);
        // Do not acquire the allocation lock from the group coordinator: the
        // allocation pass itself can remove group members. A fresh independent
        // task resets only work, never progress/items. Every level must finish
        // one PvE assignment after an RvR tour before becoming eligible again.
        bool leavingRvr = Is(bot, eAutonomousObjectiveKind.RvR);
        if (leavingRvr)
            bot.PersistentRecord.ObjectiveRvrEligibleUtc = AutonomousBotGoalPolicy.IsConfigured ? string.Empty : PveCompletionRequired;
        // Owner 2026-12-01: every PvE group exit forces a due training/unload/dye service
        // before a new PvE task. RvR group exits keep the old path.
        if (!leavingRvr && TryBeginBetweenTaskServices(bot, priorityOnly: true))
            return;
        if (TryBeginBetweenTaskServices(bot))
            return;
        Assign(bot, AutonomousBotGoalPolicy.IsConfigured ? AutonomousBotGoalPolicy.Choose(bot.Level) :
            bot.Level >= 50 && !leavingRvr ? RollLevelFiftyObjective() : eAutonomousObjectiveKind.SoloPve,
            (bot.Realm, BotGoalSettings.BandForLevel(bot.Level)), GameLoop.GameLoopTime);
        bot.PersistentRecord.CurrentCampId = string.Empty;
        bot.PersistentRecord.TargetName = string.Empty;
        bot.PersistentRecord.TravelDestination = string.Empty;
        bot.PersistentRecord.ObjectivePhase = reason;
        bot.MarkAutonomousStateDirty();
        AutonomousBotStatusPersistence.Queue(bot);
    }

    /// <summary>Ends a battleground tour: services first, then a better-level bot or another tour.</summary>
    public static void EndBattlegroundTour(GameBot bot, string reason)
    {
        if (bot?.PersistentRecord == null || !Is(bot, eAutonomousObjectiveKind.Battleground)) return;
        // Owner 2026-11-27: an exiting member leaves its battleground party first; the rest of the party continues.
        AutonomousBattlegroundSquads.Leave(bot, reason);
        // A disbanded party can leave the wait flag behind: the exiting bot must not keep waiting at the portal.
        bot.CompleteBattlegroundPickup("duty-changed");
        // Leaving the party can already start a between-task service for this bot: never override it.
        if (IsBetweenPveTasks(bot.PersistentRecord))
            return;
        // Owner 2026-12-01: training, unload/sell and dye outrank a new battleground tour.
        if (TryBeginBetweenTaskServices(bot, priorityOnly: true))
            return;
        // No teleporter stays a PvE fallback so an unreachable porter cannot loop the tour.
        bool noTeleporter = reason?.StartsWith(NoRealmTeleporterReason, StringComparison.Ordinal) == true;
        // Owner 2026-12-01: if a higher-level bot is ready for the same realm/band, the veteran
        // yields the slot and goes to PvE; the allocator sends the higher-level bot next pass.
        bool yieldSlot = !noTeleporter && ShouldYieldBattlegroundSlot(bot);
        eAutonomousObjectiveKind next = !noTeleporter && !yieldSlot && BattlegroundBelowCap(bot)
            ? eAutonomousObjectiveKind.Battleground
            : AutonomousBotGoalPolicy.IsConfigured
                ? AutonomousBotGoalPolicy.Choose(bot.Level, excludeBattlegrounds: true)
                : eAutonomousObjectiveKind.SoloPve;
        Assign(bot, next, (bot.Realm, BotGoalSettings.BandForLevel(bot.Level)), GameLoop.GameLoopTime);
        bot.PersistentRecord.CurrentCampId = bot.PersistentRecord.TargetName = bot.PersistentRecord.TravelDestination = string.Empty;
        bot.PersistentRecord.ObjectivePhase = reason;
        bot.MarkAutonomousStateDirty();
        AutonomousBotStatusPersistence.Queue(bot);
    }

    public static bool GroupMatchmakingTimedOut(OfflineWorldBotRecord record, DateTime utcNow) =>
        record != null && Parse(record.ObjectiveKind) == eAutonomousObjectiveKind.GroupPve &&
        DateTime.TryParse(record.ObjectiveAssignedUtc, null,
            System.Globalization.DateTimeStyles.RoundtripKind, out DateTime assignedUtc) &&
        utcNow.ToUniversalTime() - assignedUtc.ToUniversalTime() >= GroupMatchmakingTimeout;

    private static bool GroupMatchmakingTimedOutOnline(GameBot bot)
    {
        long key = bot.DatabaseID > 0 ? bot.DatabaseID : bot.ObjectID;
        string assignment = bot.PersistentRecord?.ObjectiveAssignmentId ?? string.Empty;
        if (!GroupWaits.TryGetValue(key, out var wait) ||
            !string.Equals(wait.Assignment, assignment, StringComparison.Ordinal))
        {
            GroupWaits[key] = (assignment, GameLoop.GameLoopTime);
            return false;
        }
        return GameLoop.GameLoopTime - wait.StartedTick >= GroupMatchmakingTimeout.TotalMilliseconds;
    }

    /// <summary>
    /// Matchmaking owns an ungrouped GroupPvE bot until it assigns the complete
    /// eight-member roster or performs the twenty-minute fallback.  The generic
    /// fifteen-minute no-movement watchdog must not race that authoritative
    /// deadline and turn a valid queue wait into a capital recovery.
    /// </summary>
    public static bool IsAwaitingGroupMatchmaking(GameBot bot) =>
        bot?.IsAutonomousWorldBot == true && !bot.IsTemporaryGroupHelper && bot.Group == null &&
        bot.PersistentRecord != null && Is(bot, eAutonomousObjectiveKind.GroupPve);

    public static bool IsProtectedGroupMatchmakingState(eAutonomousObjectiveKind kind, bool hasGroup) =>
        kind == eAutonomousObjectiveKind.GroupPve && !hasGroup;

    /// <summary>
    /// A capital relocation invalidates the controller's in-memory route and
    /// therefore must also receive a genuinely new durable assignment id. This
    /// changes no inventory, equipment, coin, level, or character data.
    /// </summary>
    public static void BeginSoloAfterCapitalRecovery(GameBot bot, string reason)
    {
        if (bot?.IsAutonomousWorldBot != true || bot.IsTemporaryGroupHelper || bot.PersistentRecord == null)
            return;
        Assign(bot, eAutonomousObjectiveKind.SoloPve,
            (bot.Realm, BotGoalSettings.BandForLevel(bot.Level)),
            GameLoop.GameLoopTime + Math.Max(1, bot.PersistentRecord.RecoveryCount));
        bot.PersistentRecord.CurrentCampId = string.Empty;
        bot.PersistentRecord.TargetName = string.Empty;
        bot.PersistentRecord.TravelDestination = string.Empty;
        bot.PersistentRecord.ObjectivePhase = reason;
        bot.MarkAutonomousStateDirty();
        AutonomousBotStatusPersistence.Queue(bot);
    }

    public static void AssignForcedRaid(GameBot bot, string eventId, bool forced = true)
    {
        if (!AutonomousRealmRaid.IsEligible(bot) || AutonomousRealmRaid.GetView(bot.Group)?.EventId != eventId) return;
        Assign(bot, eAutonomousObjectiveKind.GroupPve, (bot.Realm, 50), GameLoop.GameLoopTime, true);
        bot.PersistentRecord.ObjectiveAssignmentId = $"{(forced ? "forced" : "automatic")}-raid-{eventId}-{bot.DatabaseID}-{GameLoop.GameLoopTime}";
        bot.PersistentRecord.CurrentCampId = bot.PersistentRecord.TargetName = bot.PersistentRecord.TravelDestination = string.Empty;
        bot.PersistentRecord.ObjectivePhase = $"{(forced ? "Forced" : "Automatic")} realm event — heading to staging";
        bot.MarkAutonomousStateDirty();
        RealmCrownTracker.OnAssignmentChanged(bot);
    }

    /// <summary>Owner 2026-12-07: a bot whose group a raid has taken; RvR, whatever its goal settings say, until the raid releases it.</summary>
    public static void AssignRaid(GameBot bot, string raidId, string phase)
    {
        if (bot?.PersistentRecord == null) return;
        Assign(bot, eAutonomousObjectiveKind.RvR, (bot.Realm, 50), GameLoop.GameLoopTime, true);
        bot.PersistentRecord.ObjectiveAssignmentId = $"raid-{raidId}-{bot.DatabaseID}-{GameLoop.GameLoopTime}";
        bot.PersistentRecord.CurrentCampId = bot.PersistentRecord.TargetName = bot.PersistentRecord.TravelDestination = string.Empty;
        bot.PersistentRecord.ObjectivePhase = phase;
        bot.MarkAutonomousStateDirty();
        RealmCrownTracker.OnAssignmentChanged(bot);
    }

    /// <summary>A raid bot back to an ordinary RvR tour when the raid releases its group.</summary>
    public static void AssignRvrAfterRaid(GameBot bot, string reason)
    {
        if (bot?.PersistentRecord == null) return;
        // Forced like the raid itself: the group keeps its RvR task, so no member may be turned to PvE by its goal settings.
        Assign(bot, eAutonomousObjectiveKind.RvR, (bot.Realm, 50), GameLoop.GameLoopTime, true);
        bot.PersistentRecord.ObjectivePhase = $"Released by the raid ({reason})";
        bot.MarkAutonomousStateDirty();
        RealmCrownTracker.OnAssignmentChanged(bot);
    }

    private static void Assign(GameBot bot, eAutonomousObjectiveKind kind, (eRealm Realm, int Band) bucket, long epoch, bool forcedRaid = false)
    {
        // Recovery and task-boundary callers cannot reintroduce a disabled goal.
        if (AutonomousBotGoalPolicy.IsConfigured && !forcedRaid)
            kind = AutonomousBotGoalPolicy.EnsureAllowed(bot.Level, kind);
        // Levels 1-6 never group, with or without a Bot Goals Setting file.
        if (!forcedRaid && kind == eAutonomousObjectiveKind.GroupPve && !AutonomousBotGoalPolicy.GroupsAllowed(bot.Level))
            kind = eAutonomousObjectiveKind.SoloPve;
        OfflineWorldBotRecord record = bot.PersistentRecord;
        // eRealm.Albion and _FirstPlayerRealm share a value; ToString() labelled Albion assignments "_firstplayerrealm-...".
        string assignment = $"{GlobalConstants.RealmToName(bucket.Realm).ToLowerInvariant()}-{bucket.Band}-{epoch}-{kind}";
        if (string.Equals(record.ObjectiveKind, kind.ToString(), StringComparison.Ordinal) &&
            string.Equals(record.ObjectiveAssignmentId, assignment, StringComparison.Ordinal))
            return;

        record.ObjectiveKind = kind.ToString();
        record.ObjectiveAssignmentId = assignment;
        record.ObjectiveAssignedUtc = DateTime.UtcNow.ToString("O");
        DateTime now = DateTime.UtcNow;
        record.ObjectivePveKills = 0;
        record.ObjectivePveKillTarget = 0;
        if (kind == eAutonomousObjectiveKind.RvR)
        {
            record.ObjectiveExpiresUtc = now.Add(RollRvrTenure()).ToString("O");
            record.ObjectivePveMode = string.Empty;
        }
        else
        {
            // This is only the ungrouped matchmaking allocation lifetime.
            // A formed party's common clock replaces it once assembled.
            record.ObjectivePveMode = eAutonomousPveCompletionMode.Time.ToString();
            record.ObjectiveExpiresUtc = now.Add(RollPveTenure()).ToString("O");
        }
        if (kind == eAutonomousObjectiveKind.RvR)
            record.ObjectiveRvrEligibleUtc = string.Empty;
        record.ObjectivePhase = kind == eAutonomousObjectiveKind.RvR ? "Awaiting realm warband" : "Awaiting objective";
        record.ObjectiveProgress = kind switch
        {
            eAutonomousObjectiveKind.GroupPve => "Awaiting a party; the formed group will share one task timer",
            eAutonomousObjectiveKind.SoloPve => $"Solo timed grind ends {record.ObjectiveExpiresUtc}",
            eAutonomousObjectiveKind.Battleground => $"Battleground tour ends {record.ObjectiveExpiresUtc}",
            _ => record.ObjectiveProgress,
        };
        long waitKey = bot.DatabaseID > 0 ? bot.DatabaseID : bot.ObjectID;
        if (kind == eAutonomousObjectiveKind.GroupPve)
            GroupWaits[waitKey] = (assignment, GameLoop.GameLoopTime);
        else
            GroupWaits.TryRemove(waitKey, out _);
        bot.MarkAutonomousStateDirty();
        AutonomousBotStatusPersistence.Queue(bot);
        RealmCrownTracker.OnAssignmentChanged(bot);
    }

    public static bool IsBetweenPveTasks(OfflineWorldBotRecord record) =>
        record?.ObjectiveAssignmentId?.StartsWith(BetweenTasksPrefix, StringComparison.Ordinal) == true;

    public static bool IsBetweenPveTasks(GameBot bot) => IsBetweenPveTasks(bot?.PersistentRecord);

    public static bool WantsBetweenTaskTraining(GameBot bot) =>
        HasBetweenTaskFlag(bot?.PersistentRecord, 'T');

    public static bool WantsBetweenTaskInventory(GameBot bot) =>
        HasBetweenTaskFlag(bot?.PersistentRecord, 'I');

    public static bool WantsBetweenTaskDowntime(GameBot bot) =>
        HasBetweenTaskFlag(bot?.PersistentRecord, 'D');

    /// <summary>
    /// Closes a maintenance assignment as soon as the work it actually
    /// requested is complete.  The old path waited for the next global
    /// rebalance (or the thirty-minute lease) even after the sale/listing,
    /// purchase, or training action had succeeded, leaving stale service
    /// routes and repeated timeout messages.  Optional town downtime keeps
    /// its own controller-owned clock and is intentionally left alone here.
    /// </summary>
    public static bool TryCompleteBetweenTaskServicesIfSatisfied(GameBot bot)
    {
        if (!IsBetweenPveTasks(bot) || BetweenTaskServiceExpired(bot) || WantsBetweenTaskDowntime(bot))
            return false;

        bool trainingComplete = !WantsBetweenTaskTraining(bot) ||
            (!bot.HasSpendableAutonomousTrainingPoints && !bot.HasPendingAutonomousTraining);
        bool inventoryComplete = !WantsBetweenTaskInventory(bot) || AutonomousBotEconomy.GetNeededService(bot) == null;
        if (!trainingComplete || !inventoryComplete)
            return false;

        CompleteBetweenTaskServices(bot);
        return true;
    }

    public static bool HasBetweenTaskFlag(OfflineWorldBotRecord record, char flag)
    {
        if (!IsBetweenPveTasks(record)) return false;
        string assignment = record.ObjectiveAssignmentId;
        int end = assignment.IndexOf('-', BetweenTasksPrefix.Length);
        return end > BetweenTasksPrefix.Length &&
            assignment.AsSpan(BetweenTasksPrefix.Length, end - BetweenTasksPrefix.Length).Contains(flag);
    }

    public static bool IsIntentionalTownIdle(OfflineWorldBotRecord record, DateTime now)
    {
        return HasBetweenTaskFlag(record, 'D') && record.ObjectivePhase == AutonomousWorldBotController.TownIdlePhase &&
            record.Activity == AutonomousWorldBotController.TownIdlePhase &&
            DateTime.TryParse(record.ObjectiveExpiresUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime end) &&
            now < end.ToUniversalTime();
    }

    public static eAutonomousObjectiveKind RollLevelFiftyObjective(Random random = null)
    {
        return AutonomousBotGoalPolicy.Choose(50, random);
    }

    public static void MarkPveTaskCompleted(GameBot bot)
    {
        if (bot?.PersistentRecord == null || Is(bot, eAutonomousObjectiveKind.RvR) || IsBetweenPveTasks(bot)) return;
        bot.PersistentRecord.ObjectiveRvrEligibleUtc = string.Empty;
        bot.MarkAutonomousStateDirty();
    }

    // Called only at a task boundary, never from loot handling. Entering this
    // durable phase commits to unloading even after the first slot is freed.
    /// <summary>
    /// Whether a bot goes to its trainer before anything else: level 50 or more, no objective yet, not in a party, and spec
    /// points to spend (a dashboard bot that has trained nothing). Pure.
    /// </summary>
    public static bool NeedsFirstTraining(int level, bool hasAssignment, bool inGroup, bool trainingPending, bool pointsToSpend) =>
        level >= 50 && !hasAssignment && !inGroup && trainingPending && pointsToSpend;

    /// <param name="ignoreAssignment">At login a bot that was assigned before it ever trained (an RvR tour saved untrained) goes too.</param>
    public static bool NeedsFirstTraining(GameBot bot, bool ignoreAssignment = false) => bot?.PersistentRecord != null &&
        NeedsFirstTraining(bot.Level, !ignoreAssignment && !string.IsNullOrWhiteSpace(bot.PersistentRecord.ObjectiveAssignmentId),
            bot.Group != null, bot.HasPendingAutonomousTraining, bot.HasSpendableAutonomousTrainingPoints);

    /// <summary>Sends a bot that has trained nothing to its class trainer before its first objective; false when it does not need to go.</summary>
    public static bool TryBeginFirstTraining(GameBot bot, bool ignoreAssignment = false)
    {
        lock (Sync)
        {
            if (!NeedsFirstTraining(bot, ignoreAssignment) || !TryBeginBetweenTaskServices(bot, forceTraining: true))
                return false;
            DOL.Logging.LoggerManager.Create(typeof(AutonomousObjectiveAssignments)).Info(
                $"AUTONOMOUS_FIRST_TRAINING bot=\"{bot.Name}\" id={bot.DatabaseID} class={bot.CharacterClass?.Name} level={bot.Level} " +
                $"realm={GlobalConstants.RealmToName(bot.Realm)}");
            return true;
        }
    }

    private static bool TryBeginBetweenTaskServices(GameBot bot, bool forceTraining = false, bool priorityOnly = false)
    {
        if (bot?.PersistentRecord == null || bot.Group != null)
            return false;

        BetweenTaskPlan plan;
        bool dye;
        bool downtime;
        if (priorityOnly)
        {
            // Owner 2026-12-01: training, unload/sell and dye outrank a new battleground tour;
            // the optional town downtime is left to ordinary PvE task boundaries.
            bool train = bot.HasSpendableAutonomousTrainingPoints;
            bool unload = AutonomousBotEconomy.IsBackpackNearlyFull(bot);
            dye = !unload && AutonomousBotDyeing.NeedsTrip(bot);
            if (!train && !unload && !dye)
                return false;
            plan = new BetweenTaskPlan(train, unload || dye);
            downtime = false;
        }
        else
        {
            // Unload at this task boundary when the bag is nearly full, not only
            // when completely full: otherwise the next task leaves loot on the ground.
            plan = RollBetweenTaskPlan(bot.HasSpendableAutonomousTrainingPoints,
                AutonomousBotEconomy.IsBackpackNearlyFull(bot), Random.Shared.NextDouble(), Random.Shared.NextDouble());
            if (forceTraining && bot.HasSpendableAutonomousTrainingPoints)
                plan = plan with { Train = true };
            // Services are only looked for while the inventory flag is set, and that flag came only with a nearly full bag: a bot
            // with pieces to tint (and a dye trip due) takes the inventory phase too, so that it reaches the capital dye merchants.
            dye = !plan.Unload && AutonomousBotDyeing.NeedsTrip(bot);
            if (dye)
                plan = plan with { Unload = true };
            // The first visit to the trainer is not a break: no town idling on top of it.
            // Owner 2026-12-01: no town downtime below level 50.
            downtime = TownDowntimeAllowed(bot.Level) && !forceTraining &&
                AutonomousTownDowntime.RollAtTaskBoundary(Random.Shared.NextDouble());
            if (!plan.Train && !plan.Unload && !downtime) return false;
        }
        OfflineWorldBotRecord record = bot.PersistentRecord;
        record.ObjectiveKind = eAutonomousObjectiveKind.SoloPve.ToString();
        record.ObjectiveAssignmentId = BetweenTasksPrefix + (plan.Train ? "T" : "") + (plan.Unload ? "I" : "") + (downtime ? "D" : "") +
            "-" + bot.DatabaseID + "-" + GameLoop.GameLoopTime;
        record.ObjectiveAssignedUtc = DateTime.UtcNow.ToString("O");
        // A failed service route cannot trap the bot forever either. Existing
        // movement/progress watchdogs still operate during the trip.
        record.ObjectiveExpiresUtc = DateTime.UtcNow.Add(MaximumBetweenTaskDuration).ToString("O");
        record.ObjectivePveMode = eAutonomousPveCompletionMode.Time.ToString();
        record.ObjectivePveKillTarget = 0;
        record.ObjectivePhase = "Between tasks";
        record.CurrentCampId = string.Empty;
        record.TargetName = string.Empty;
        record.TravelDestination = string.Empty;
        record.ObjectiveProgress = "Task complete; " + (plan.Train ? "train earned specialization points; " : "") +
            (plan.Unload ? (dye ? "tint armor at the capital dye merchants; " : "unload backpack; ") : "") + (downtime ? "15-30 minute town break if reachable within the maintenance budget; " : "") + "then choose the next task";
        AutonomousBotEconomy.MarkInventoryChanged(bot);
        bot.MarkAutonomousStateDirty();
        AutonomousBotStatusPersistence.Queue(bot);
        return true;
    }

    public static bool BetweenTaskServiceExpired(GameBot bot) => IsBetweenPveTasks(bot) &&
        (!DateTime.TryParse(bot.PersistentRecord.ObjectiveExpiresUtc, null,
             System.Globalization.DateTimeStyles.RoundtripKind, out DateTime due) || due.ToUniversalTime() <= DateTime.UtcNow);

    public static void CompleteBetweenTaskServices(GameBot bot)
    {
        if (!IsBetweenPveTasks(bot)) return;
        if (BetweenTaskServiceExpired(bot))
        {
            if (FallbackLog.Allow($"between-task:{bot.DatabaseID}", GameLoop.GameLoopTime,
                    BetweenTaskDiagnosticWindowMilliseconds, out int suppressed))
                Log.Info($"AUTONOMOUS_BETWEEN_TASK_TIMEOUT bot=\"{bot.Name}\" id={bot.DatabaseID} level={bot.Level} " +
                         $"region={bot.CurrentRegionID} x={bot.X} y={bot.Y} z={bot.Z} " +
                         $"goal=\"{bot.PersistentRecord.CurrentGoal}\" activity=\"{bot.PersistentRecord.Activity}\" " +
                         $"assignment=\"{bot.PersistentRecord.ObjectiveAssignmentId}\"" + LogRateLimiter.SuppressedSuffix(suppressed));
        }
        bool pveRequired = bot.PersistentRecord.ObjectiveRvrEligibleUtc == PveCompletionRequired;
        Assign(bot, AutonomousBotGoalPolicy.IsConfigured ? AutonomousBotGoalPolicy.Choose(bot.Level) :
            bot.Level >= 50 && !pveRequired ? RollLevelFiftyObjective() : eAutonomousObjectiveKind.SoloPve,
            (bot.Realm, BotGoalSettings.BandForLevel(bot.Level)), GameLoop.GameLoopTime);
    }
}
