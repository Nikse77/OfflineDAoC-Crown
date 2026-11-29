using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS;

/// <summary>
/// Owner 2026-10-31, step 4 of the RvR plan for the level-50 bots: what a realm's force goes to assault when it has nothing more
/// urgent (a defense, an own relic, a siege of its realm already running; those are the event layer's business).
/// First it retakes a keep of its own frontier that another realm holds, chosen at random among the normal keeps it can attack.
/// Only when it holds all its own frontier's keeps may it go to conquer a keep of another realm: the two enemy frontiers alternate,
/// one attempt each; in the chosen frontier the normal keeps are weighted by distance from the realm's entry (portal) keep with
/// 25/21/18/14/11/7/4 for the first seven, renormalised to 100 when fewer are available. Relic keeps are never automatic targets.
/// The gap after an automatic attempt is a random 30 to 60 minutes (it was 25 to 45; owner 2026-11-29), drawn at the end of each
/// attempt, and a retake waits for it too.
/// </summary>
public static class AutonomousRvrCampaign
{
    /// <summary>Owner 2026-10-31: at least this long between one conquest attempt of a realm and the next.
    /// Owner 2026-11-29: the drawn gap is 30 to 60 minutes; forty remains the fallback until a realm has drawn its own.</summary>
    public const long ConquestGapMilliseconds = 40 * 60_000;

    /// <summary>Owner 2026-11-29: after each attempt the realm draws its next gap between these two values.</summary>
    public const long ConquestGapMinimumMilliseconds = 30 * 60_000;
    public const long ConquestGapMaximumMilliseconds = 60 * 60_000;

    /// <summary>The draw in [0, 1) that sets a realm's next gap; tests replace it.</summary>
    public static Func<double> Roll = () => Random.Shared.NextDouble();

    private static readonly ConcurrentDictionary<eRealm, long> LastConquest = new();
    private static readonly ConcurrentDictionary<eRealm, long> Gap = new();

    /// <summary>Owner 2026-11-29: the enemy frontier of the last conquest, so the next conquest alternates to the other one.</summary>
    private static readonly ConcurrentDictionary<eRealm, ushort> LastConquestRegion = new();

    /// <summary>The base distance weights for the first seven normal keeps, nearest first; the table totals 100.</summary>
    private static readonly int[] BaseDistanceWeights = [25, 21, 18, 14, 11, 7, 4];

    /// <summary>The gap this realm waits after its last attempt (the old forty minutes until it has drawn one).</summary>
    public static long GapFor(eRealm realm) => Gap.TryGetValue(realm, out long gap) ? gap : ConquestGapMilliseconds;

    /// <summary>The frontier map of a realm: Albion 1, Midgard 100, Hibernia 200.</summary>
    public static ushort HomeRegion(eRealm realm) => RealmRaidNeutralEvents.HomeRegion(realm);

    public static bool ConquestGapElapsed(long? lastAttemptTick, long nowTick, long gapMilliseconds = ConquestGapMilliseconds) =>
        lastAttemptTick is not { } last || nowTick - last >= gapMilliseconds;

    public static long? LastConquestTick(eRealm realm) => LastConquest.TryGetValue(realm, out long tick) ? tick : null;

    /// <summary>The enemy frontier of the realm's last conquest, or null when it has not conquered in this session.</summary>
    public static ushort? LastConquestRegionOf(eRealm realm) =>
        LastConquestRegion.TryGetValue(realm, out ushort region) ? region : null;

    /// <summary>
    /// Records the end of an automatic attempt. The gap is always drawn; <paramref name="conquestRegion"/> is set only for a
    /// conquest (not for a retake), so the next conquest alternates to the other enemy frontier.
    /// </summary>
    public static void RecordConquest(eRealm realm, long nowTick, ushort? conquestRegion = null)
    {
        LastConquest[realm] = nowTick;
        long gap = ConquestGapMinimumMilliseconds +
                   (long)(Math.Clamp(Roll(), 0d, 1d) * (ConquestGapMaximumMilliseconds - ConquestGapMinimumMilliseconds));
        Gap[realm] = gap;
        if (conquestRegion is { } region)
            LastConquestRegion[realm] = region;
        var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrCampaign));
        if (log.IsInfoEnabled)
        {
            string frontier = conquestRegion is { } chosen ? $" region={chosen}" : string.Empty;
            log.Info($"RVR_CONQUEST_GAP_ROLL realm={realm} waitMinutes={gap / 60_000}{frontier}");
        }
    }

    /// <summary>
    /// The keep a force opens an assault on, or null: a retake of its own frontier first (<paramref name="conquest"/> false), else,
    /// when the realm holds all its own frontier's keeps and the gap since its last attempt has passed, a normal keep in one of the
    /// other two frontiers (conquest true). The enemy frontiers alternate: after a conquest in one, the next tries the other. Within
    /// the chosen frontier the available keeps are ranked by distance from the realm's entry keep and picked with the 25/21/18/14/11/7/4
    /// weights, renormalised when fewer than seven are available.
    /// <paramref name="assaultable"/> are the enemy keeps free to be attacked (no siege, no cooldown); relic keeps are ignored here.
    /// <paramref name="homeLost"/> is whether another realm holds any normal keep of the realm's own frontier, whatever its state;
    /// <paramref name="entry"/> gives the realm's entry keep in a frontier, when known.
    /// </summary>
    public static AutonomousRvrEventLayer.LiveObjective SelectAssault(eRealm realm,
        IReadOnlyCollection<AutonomousRvrEventLayer.LiveObjective> assaultable, bool homeLost, long? lastConquestTick, long nowTick,
        Func<ushort, (int X, int Y)?> entry, Random random, out bool conquest, ushort? lastConquestRegion = null)
    {
        conquest = false;
        // Owner 2026-11-29: relic keeps cannot be conquered; only normal keeps are automatic targets.
        AutonomousRvrEventLayer.LiveObjective[] normal = assaultable
            .Where(objective => !objective.IsRelicKeep && objective.Kind == AutonomousRvrEventLayer.Intent.AssaultKeep)
            .ToArray();
        // Owner 2026-11-12: the pause after an attempt holds for a retake of the realm's own frontier too (it used to be only for a conquest).
        if (!ConquestGapElapsed(lastConquestTick, nowTick, GapFor(realm)))
            return null;
        ushort home = HomeRegion(realm);
        AutonomousRvrEventLayer.LiveObjective[] retake = normal.Where(objective => objective.RegionId == home).ToArray();
        if (retake.Length > 0)
            return retake[random.Next(retake.Length)];
        if (homeLost)
            return null;

        ushort[] enemyFrontiers = new ushort[] { 1, 100, 200 }.Where(region => region != home).ToArray();
        AutonomousRvrEventLayer.LiveObjective[][] byFrontier = enemyFrontiers
            .Select(region => normal.Where(objective => objective.RegionId == region).ToArray())
            .ToArray();
        int chosen = ChooseFrontier(enemyFrontiers, byFrontier, lastConquestRegion, random);
        if (chosen < 0)
            return null;

        conquest = true;
        (int X, int Y)? gate = entry(enemyFrontiers[chosen]);
        return PickByDistance(byFrontier[chosen], gate, random);
    }

    /// <summary>
    /// The frontier to try: after a conquest, the other enemy frontier first and the previous one only as a fallback;
    /// before any conquest, one of the frontiers that has a keep, at random.
    /// </summary>
    private static int ChooseFrontier(ushort[] frontiers, AutonomousRvrEventLayer.LiveObjective[][] candidates,
        ushort? lastConquestRegion, Random random)
    {
        int last = lastConquestRegion is { } region ? Array.IndexOf(frontiers, region) : -1;
        if (last >= 0)
        {
            int other = 1 - last;
            if (candidates[other].Length > 0) return other;
            if (candidates[last].Length > 0) return last;
            return -1;
        }

        int[] available = Enumerable.Range(0, frontiers.Length)
            .Where(index => candidates[index].Length > 0)
            .ToArray();
        if (available.Length == 0)
            return -1;
        return available[random.Next(available.Length)];
    }

    /// <summary>
    /// The integer weights for <paramref name="availableCount"/> available keeps, nearest first. With seven they are
    /// 25/21/18/14/11/7/4; with fewer the first weights are renormalised to 100 with the largest remainder, so the total is always 100.
    /// </summary>
    public static int[] DistanceWeightsFor(int availableCount)
    {
        availableCount = Math.Clamp(availableCount, 0, BaseDistanceWeights.Length);
        if (availableCount == 0)
            return [];

        int total = 0;
        for (int i = 0; i < availableCount; i++)
            total += BaseDistanceWeights[i];

        int[] weights = new int[availableCount];
        (int Index, double Remainder)[] remainders = new (int, double)[availableCount];
        int assigned = 0;
        for (int i = 0; i < availableCount; i++)
        {
            double exact = BaseDistanceWeights[i] * 100.0 / total;
            weights[i] = (int)Math.Floor(exact);
            remainders[i] = (i, exact - weights[i]);
            assigned += weights[i];
        }

        int left = 100 - assigned;
        foreach ((int Index, double Remainder) pick in remainders
                     .OrderByDescending(entry => entry.Remainder)
                     .ThenBy(entry => entry.Index)
                     .Take(left))
            weights[pick.Index]++;
        return weights;
    }

    /// <summary>The keep among <paramref name="candidates"/> picked by distance; the nearest seven get the table weights.</summary>
    private static AutonomousRvrEventLayer.LiveObjective PickByDistance(
        AutonomousRvrEventLayer.LiveObjective[] candidates, (int X, int Y)? gate, Random random)
    {
        if (candidates.Length == 0)
            return null;
        // No running server (unit tests): no entry keep to measure from, so keep the old uniform choice.
        if (gate is not { } point)
            return candidates[random.Next(candidates.Length)];

        AutonomousRvrEventLayer.LiveObjective[] ranked = candidates
            .OrderBy(objective => Distance(objective.X, objective.Y, point.X, point.Y))
            .ThenBy(objective => objective.Id, StringComparer.Ordinal)
            .Take(BaseDistanceWeights.Length)
            .ToArray();
        int[] weights = DistanceWeightsFor(ranked.Length);
        int roll = random.Next(100);
        int cumulative = 0;
        for (int i = 0; i < ranked.Length; i++)
        {
            cumulative += weights[i];
            if (roll < cumulative)
                return ranked[i];
        }
        return ranked[^1];
    }

    private static double Distance(int x1, int y1, int x2, int y2)
    {
        double dx = x1 - x2, dy = y1 - y2;
        return dx * dx + dy * dy;
    }

    /// <summary>The realm's portal keep in a frontier, the way in of its forces; null when it cannot be read.</summary>
    public static (int X, int Y)? EntryKeep(eRealm realm, ushort region)
    {
        try
        {
            DOL.GS.Keeps.AbstractGameKeep keep = GameServer.Instance == null ? null : GameServer.KeepManager?.GetKeepsOfRegion(region)
                .FirstOrDefault(candidate => candidate.IsPortalKeep && candidate.Realm == realm);
            return keep == null ? null : (keep.X, keep.Y);
        }
        catch (Exception)
        {
            return null;   // no running server (unit tests): the choice among the keeps is random
        }
    }
}
