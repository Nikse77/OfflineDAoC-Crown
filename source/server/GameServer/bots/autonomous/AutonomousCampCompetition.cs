using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS;

/// <summary>
/// Bots spread over a zone's camps instead of piling into one (owner 2026-10-29: 84 level 19-23 bots shared four brown
/// bear and moor wolf camps in Cornwall while other camps stood empty). The camp draw was weighted only by live spawns,
/// blind to how many bots were already there. Now a camp counts as crowded when its bots outnumber half its live
/// monsters (at least two bots allowed); the draw takes only uncrowded camps while any is left, otherwise the least
/// crowded ones. No monster is added or moved, and nothing else about the choice changes.
/// </summary>
public static class AutonomousCampCompetition
{
    private const long RefreshMilliseconds = 30_000;
    private static readonly object Sync = new();
    private static Dictionary<string, int> _occupancy = new(StringComparer.OrdinalIgnoreCase);
    private static long _nextRefresh;

    /// <summary>Owner 2026-11-27: a PvE party reserves the camp it selected while it travels, so another party
    /// does not pick the same camp before either arrives. RvR never reads or writes this table.</summary>
    public const int PveReservationMilliseconds = 30 * 60_000;
    private sealed record PveReservation(string GroupId, int PartySize, long Until);
    private static readonly Dictionary<string, PveReservation> _pveReservations = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The camp a bot counts at: its own, or, as a member of a PvE group whose leader has a camp (<paramref name="leaderCamp"/>, null
    /// for any other bot), the leader's. Pure.
    /// </summary>
    public static string CampForCountPve(string ownCamp, string leaderCamp) =>
        string.IsNullOrEmpty(leaderCamp) ? ownCamp : leaderCamp;

    /// <summary>Pure rule: more bots than half the camp's live monsters (two always fit).</summary>
    public static bool Crowded(int bots, int liveMobs) => bots > Math.Max(2, liveMobs / 2);

    /// <summary>How crowded a camp is: bots per live monster.</summary>
    public static double Pressure(int bots, int liveMobs) => bots / (double)Math.Max(1, liveMobs);

    public static int Occupancy(string campId) => Occupancy(campId, false, GameLoop.GameLoopTime);

    /// <summary>Bots at a camp, plus the PvE parties that reserved it when <paramref name="includePveReservations"/> is true.
    /// The caller's own group is not counted twice.</summary>
    public static int Occupancy(string campId, bool includePveReservations, long now, string excludedPveGroupId = null)
    {
        if (string.IsNullOrEmpty(campId))
            return 0;
        Refresh();
        lock (Sync)
        {
            int count = _occupancy.GetValueOrDefault(campId);
            if (includePveReservations)
                count += PveReservationBotsLocked(campId, now, excludedPveGroupId);
            return count;
        }
    }

    /// <summary>Reserve a camp for a PvE party. A different party's live reservation refuses the claim.</summary>
    public static bool TryReservePve(string campId, string groupId, int partySize, long now,
        long ttlMilliseconds = PveReservationMilliseconds)
    {
        if (string.IsNullOrEmpty(campId) || string.IsNullOrEmpty(groupId) || partySize <= 0)
            return false;
        lock (Sync)
        {
            PrunePveReservationsLocked(now);
            if (_pveReservations.TryGetValue(campId, out PveReservation existing) &&
                !string.Equals(existing.GroupId, groupId, StringComparison.Ordinal))
                return false;
            _pveReservations[campId] = new(groupId, partySize, now + Math.Max(1, ttlMilliseconds));
            return true;
        }
    }

    public static void ReleasePve(string campId, string groupId)
    {
        if (string.IsNullOrEmpty(campId) || string.IsNullOrEmpty(groupId))
            return;
        lock (Sync)
        {
            if (_pveReservations.TryGetValue(campId, out PveReservation existing) &&
                string.Equals(existing.GroupId, groupId, StringComparison.Ordinal))
                _pveReservations.Remove(campId);
        }
    }

    public static int PveReservationBots(string campId, long now, string excludedPveGroupId = null)
    {
        if (string.IsNullOrEmpty(campId))
            return 0;
        lock (Sync)
            return PveReservationBotsLocked(campId, now, excludedPveGroupId);
    }

    private static int PveReservationBotsLocked(string campId, long now, string excludedPveGroupId = null)
    {
        PrunePveReservationsLocked(now);
        if (!_pveReservations.TryGetValue(campId, out PveReservation reservation))
            return 0;
        return string.Equals(reservation.GroupId, excludedPveGroupId, StringComparison.Ordinal)
            ? 0 : reservation.PartySize;
    }

    private static void PrunePveReservationsLocked(long now)
    {
        if (_pveReservations.Count == 0)
            return;
        foreach (string camp in _pveReservations.Where(pair => pair.Value.Until <= now).Select(pair => pair.Key).ToArray())
            _pveReservations.Remove(camp);
    }

    private static void Refresh()
    {
        long now = GameLoop.GameLoopTime;
        lock (Sync)
        {
            if (now < _nextRefresh)
                return;
            _nextRefresh = now + RefreshMilliseconds;
        }
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (GameBot bot in AutonomousBotRegistry.Snapshot())
        {
            if (bot is not { IsAlive: true })
                continue;
            // Owner 2026-11-22: only a PvE group's leader plans the camp (and writes it in its record), so the members of a group
            // counted for nothing and five groups of eight stood at one camp that was "quiet" by this count: a member of a PvE
            // group counts at its leader's camp.
            bool inPveGroup = bot.Group != null && AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.GroupPve);
            string camp = CampForCountPve(bot.PersistentRecord?.CurrentCampId,
                inPveGroup ? (bot.Group.LivingLeader as GameBot)?.PersistentRecord?.CurrentCampId : null);
            if (!string.IsNullOrEmpty(camp))
                counts[camp] = counts.GetValueOrDefault(camp) + 1;
        }
        lock (Sync)
            _occupancy = counts;
    }

    /// <summary>
    /// The camps to draw from: the uncrowded ones, or when every camp is crowded the least crowded third (at least one).
    /// <paramref name="own"/> is the bot's own current camp, which does not count itself as competition.
    /// </summary>
    public static T[] PreferQuiet<T>(T[] camps, Func<T, string> id, Func<T, int> liveMobs, string own = null, int partySize = 1,
        bool includePveReservations = false, string ownGroupId = null)
    {
        if (camps.Length <= 1)
            return camps;
        int Bots(T camp)
        {
            int count = Occupancy(id(camp), includePveReservations, GameLoop.GameLoopTime, ownGroupId);
            if (own != null && string.Equals(id(camp), own, StringComparison.OrdinalIgnoreCase))
                count = Math.Max(0, count - partySize);
            return count + partySize;
        }
        T[] quiet = camps.Where(camp => !Crowded(Bots(camp), liveMobs(camp))).ToArray();
        if (quiet.Length > 0)
            return quiet;
        return camps.OrderBy(camp => Pressure(Bots(camp), liveMobs(camp)))
            .Take(Math.Max(1, camps.Length / 3)).ToArray();
    }
}
