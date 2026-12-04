using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.GS.Keeps;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// A realm's battleground assault goes in as one wave. Run 5 (2026-10-14): in all five battlegrounds about half of the
/// bots fought the other realms in the open field (median 3,700-5,600 units from the central keep) and at most a
/// handful of any realm stood at the keep, so the gates were broken and rebuilt for hours and no lord was ever
/// touched. Now the realm's bots gather at a staging point on their side of the keep and assault together once most
/// of them are there (or after four minutes with at least twelve, or the wave size when smaller); when the wave is
/// spent they gather again.
/// </summary>
public static class AutonomousBattlegroundWave
{
    private static readonly Logger Log = LoggerManager.Create(typeof(AutonomousBattlegroundWave));

    public const float StagingDistance = 2_500f;
    public const int MinimumWave = 8;
    public const long GatherPatienceMilliseconds = 4 * 60_000;
    public const long WaveSpentCheckMilliseconds = 3 * 60_000;
    public const int WaveSpentNearKeep = 4;
    private const int GatheredRadius = 900;
    // The staging point is 2,500 from the keep and the gathered radius reaches 900 beyond it.
    public const int ParticipantRadius = 3_400;

    // Owner 2026-12-04: one wave per battleground at a time, with one realm active. The per-BG
    // interval is 5-45 minutes; if no realm has the minimum bots, retry after five minutes
    // without consuming the interval. A call still lasts at most thirty minutes.
    public const long MinimumCallIntervalMilliseconds = 5 * 60_000L;
    public const long MaximumCallIntervalMilliseconds = 45 * 60_000L;
    public const long AssaultCallMilliseconds = 30 * 60_000L;
    public const long NoEligibleRetryMilliseconds = 5 * 60_000L;

    private sealed class Wave
    {
        public Vector3? Staging;
        public long GatherSince, GoingSince, NextCount, NextTotalCount;
        public bool Going;
        public int Total, Gathered, NearKeep;
        public bool Called;
        public long CallUntilTick;
        public readonly HashSet<long> Participants = new();
    }

    private sealed class RegionWave
    {
        public long NextCallTick;
        public long RetryTick;
        public eRealm ActiveRealm = eRealm.None;
        public eRealm LastRealm = eRealm.None;
        public long CallUntilTick;
    }

    private static readonly ConcurrentDictionary<(ushort Region, eRealm Realm), Wave> Waves = new();
    private static readonly ConcurrentDictionary<ushort, RegionWave> Regions = new();
    private static readonly eRealm[] RealmOrder = [eRealm.Albion, eRealm.Midgard, eRealm.Hibernia];

    /// <summary>Owner 2026-12-04: one gathering point for the whole Cathal battleground. The direct
    /// line from the portal keeps is cut by the map border; the zone road graph reaches this field
    /// point from all three arrivals through the mile gates. The heading is not used for gathering.</summary>
    private static readonly Dictionary<ushort, Vector3> FixedStaging = new()
    {
        [165] = new(578488f, 557481f, 3941f),
    };

    /// <summary>The fixed staging point of a battleground, when it has one.</summary>
    public static bool TryFixedStaging(ushort regionId, out Vector3 point) =>
        FixedStaging.TryGetValue(regionId, out point);

    private static Wave NewWave(long now) => new() { GatherSince = now };

    private static RegionWave NewRegionWave(long now) =>
        new() { NextCallTick = now + RollCallInterval(Random.Shared) };

    public static long RollCallInterval(Random random) =>
        random.NextInt64(MinimumCallIntervalMilliseconds, MaximumCallIntervalMilliseconds + 1);

    /// <summary>Owner 2026-12-04: the next realm after <paramref name="last"/> in Albion, Midgard,
    /// Hibernia order that is eligible; None when none is eligible.</summary>
    public static eRealm NextRealm(eRealm last, Func<eRealm, bool> eligible)
    {
        int start = Array.IndexOf(RealmOrder, last);
        for (int step = 1; step <= RealmOrder.Length; step++)
        {
            eRealm candidate = RealmOrder[(start + step + RealmOrder.Length) % RealmOrder.Length];
            if (eligible(candidate)) return candidate;
        }
        return eRealm.None;
    }

    /// <summary>
    /// True while this realm's assault call on the central keep lasts. One realm at a time per
    /// battleground: the per-BG timer chooses the next eligible realm in Albion, Midgard,
    /// Hibernia order (at least <see cref="MinimumWave"/> bots inside, the holder excluded).
    /// A call lasts at most <see cref="AssaultCallMilliseconds"/>; when none is eligible it
    /// retries after <see cref="NoEligibleRetryMilliseconds"/> without consuming the interval.
    /// </summary>
    public static bool AssaultCalled(BattlegroundBrackets.Bracket bracket, eRealm realm, AbstractGameKeep central)
    {
        if (bracket == null || central == null) return false;
        long now = GameLoop.GameLoopTime;
        RegionWave region = Regions.GetOrAdd(bracket.RegionId, _ => NewRegionWave(now));
        Wave wave = Waves.GetOrAdd((bracket.RegionId, realm), _ => NewWave(now));
        lock (region)
        {
            if (region.ActiveRealm == realm)
            {
                lock (wave)
                {
                    if (!wave.Called)
                    {
                        ClearActive(region, realm, now);
                        return false;
                    }
                    if (now >= wave.CallUntilTick || central.Realm == realm)
                        EndCall(wave, region, bracket, realm, now,
                            central.Realm == realm ? "keep taken" : "time up");
                    return wave.Called;
                }
            }
            if (region.ActiveRealm != eRealm.None)
                return false;
            if (now < region.NextCallTick || now < region.RetryTick)
                return false;
            eRealm chosen = NextRealm(region.LastRealm, candidate =>
                candidate != central.Realm && CountRealmBots(bracket.RegionId, candidate) >= MinimumWave);
            if (chosen == eRealm.None)
            {
                region.RetryTick = now + NoEligibleRetryMilliseconds;
                return false;
            }
            Wave chosenWave = Waves.GetOrAdd((bracket.RegionId, chosen), _ => NewWave(now));
            lock (chosenWave)
            {
                chosenWave.Total = CountRealmBots(bracket.RegionId, chosen);
                chosenWave.Called = true;
                chosenWave.CallUntilTick = now + AssaultCallMilliseconds;
                chosenWave.Going = false;
                chosenWave.GatherSince = now;
                chosenWave.Participants.Clear();
                RecordParticipants(chosenWave, bracket, chosen, central);
                region.ActiveRealm = chosen;
                region.LastRealm = chosen;
                region.CallUntilTick = chosenWave.CallUntilTick;
                region.RetryTick = 0;
                Log.Info($"BG_ASSAULT_CALLED battleground={bracket.Name} realm={GlobalConstants.RealmToName(chosen)} " +
                         $"keep=\"{central.Name}\" inside={chosenWave.Total} minutes={AssaultCallMilliseconds / 60_000}");
            }
            return chosen == realm;
        }
    }

    /// <summary>
    /// True while this realm's assault call lasts. Read only: the call starts and ends in
    /// <see cref="AssaultCalled"/> and <see cref="MaintainCalls"/>.
    /// </summary>
    public static bool IsCalled(ushort regionId, eRealm realm) =>
        Regions.TryGetValue(regionId, out RegionWave region) &&
        region.ActiveRealm == realm && GameLoop.GameLoopTime < region.CallUntilTick;

    /// <summary>Owner 2026-11-27: a participant is defeated when it is dead or has released at the portal keep.
    /// Owner 2026-11-28: this is a state detector only; a defeated wave no longer ends the assault call.</summary>
    public static bool ParticipantStillFighting(bool isAlive, bool waitingFromRelease) =>
        isAlive && !waitingFromRelease;

    /// <summary>Owner 2026-11-27: a wave with participants and none still standing. Owner 2026-11-28: the call
    /// no longer ends here: the party regroups at the portal keep and rejoins the same assault.</summary>
    public static bool ParticipantsDefeated(int participants, int stillStanding) =>
        participants > 0 && stillStanding == 0;

    /// <summary>Owner 2026-11-28: the call ends only when the keep is taken, the thirty minutes are over, or no
    /// participant is left in the region. A wave whose participants are all down or released keeps its call so the
    /// party can regroup and rejoin.</summary>
    public static bool ShouldEndCall(bool keepTaken, bool timeUp, int participantsRemaining) =>
        keepTaken || timeUp || participantsRemaining == 0;

    private static void EndCall(Wave wave, RegionWave region, BattlegroundBrackets.Bracket bracket, eRealm realm,
        long now, string reason)
    {
        wave.Called = false;
        wave.Going = false;
        wave.GatherSince = now;
        if (region.ActiveRealm == realm)
            ClearActive(region, realm, now);
        Log.Info($"BG_ASSAULT_CALL_ENDED battleground={bracket.Name} realm={GlobalConstants.RealmToName(realm)} reason=\"{reason}\" " +
                 $"nextInMinutes={(region.NextCallTick - now) / 60_000}");
    }

    private static void ClearActive(RegionWave region, eRealm realm, long now)
    {
        region.ActiveRealm = eRealm.None;
        region.LastRealm = realm;
        region.CallUntilTick = 0;
        region.NextCallTick = now + RollCallInterval(Random.Shared);
        region.RetryTick = 0;
    }

    /// <summary>Owner 2026-11-28: a call ends when the keep is taken, the thirty minutes are over, or no participant
    /// is left in the region. A wave whose participants are all down or released keeps its call: the party regroups
    /// at the portal keep and rejoins the same assault.</summary>
    public static void MaintainCalls()
    {
        if (Regions.IsEmpty) return;
        long now = GameLoop.GameLoopTime;
        foreach (var pair in Regions.ToArray())
        {
            ushort regionId = pair.Key;
            RegionWave region = pair.Value;
            eRealm realm = region.ActiveRealm;
            if (realm == eRealm.None) continue;
            BattlegroundBrackets.Bracket bracket = BattlegroundBrackets.ForRegion(regionId);
            if (bracket == null) continue;
            AbstractGameKeep central = GameServer.KeepManager.GetKeepsOfRegion(regionId)
                .FirstOrDefault(keep => !keep.IsPortalKeep);
            if (central == null) continue;
            Wave wave = Waves.GetOrAdd((regionId, realm), _ => NewWave(now));
            lock (region)
            {
                if (region.ActiveRealm != realm) continue;
                lock (wave)
                {
                    if (!wave.Called)
                    {
                        ClearActive(region, realm, now);
                        continue;
                    }
                    if (central.Realm == realm)
                    {
                        EndCall(wave, region, bracket, realm, now, "keep taken");
                        continue;
                    }
                    if (now >= wave.CallUntilTick)
                    {
                        EndCall(wave, region, bracket, realm, now, "time up");
                        continue;
                    }
                    if (wave.Participants.Count == 0) continue;
                    // Keep a participant that is still in the region even while it is dead or waiting at the
                    // portal keep after a release: its party is regrouping for this same assault.
                    wave.Participants.RemoveWhere(id =>
                        !AutonomousBotRegistry.TryGet(id, out GameBot other) ||
                        other.Realm != realm || other.CurrentRegionID != regionId);
                    if (ShouldEndCall(false, false, wave.Participants.Count))
                        EndCall(wave, region, bracket, realm, now, "participants left");
                }
            }
        }
    }

    /// <summary>Owner 2026-11-27: the bots that went in with the wave. Owner 2026-11-28: being defeated no longer
    /// ends the call; a participant that leaves the region does.</summary>
    private static void RecordParticipants(Wave wave, BattlegroundBrackets.Bracket bracket, eRealm realm,
        AbstractGameKeep central, Vector3? staging = null)
    {
        Point3D keepPoint = new(central.X, central.Y, central.Z);
        Point3D stagePoint = staging is { } point
            ? new Point3D((int)Math.Round(point.X), (int)Math.Round(point.Y), (int)Math.Round(point.Z))
            : null;
        foreach (GameBot other in AutonomousBotRegistry.Snapshot())
        {
            if (!other.IsAlive || other.Realm != realm || other.CurrentRegionID != bracket.RegionId)
                continue;
            if (other.IsWithinRadius(keepPoint, ParticipantRadius) ||
                stagePoint != null && other.IsWithinRadius(stagePoint, GatheredRadius))
                wave.Participants.Add(other.DatabaseID);
        }
    }

    /// <summary>
    /// Too few of the realm's bots in the battleground for any wave (fewer than <see cref="MinimumWave"/>): they roam the
    /// field instead of the keep. The owner's 2026-10-17 session: Thidranki held 1-2 bots per realm (the roster has 47
    /// bots of levels 20-24); they waited at the staging point for a wave of eight that never came, and single bots
    /// that strayed into the keep's guards announced sieges that went nowhere.
    /// </summary>
    public static bool TooFewForAssault(eRealm realm, BattlegroundBrackets.Bracket bracket)
    {
        if (bracket == null) return false;
        long now = GameLoop.GameLoopTime;
        Wave wave = Waves.GetOrAdd((bracket.RegionId, realm), _ => NewWave(now));
        lock (wave)
        {
            if (now >= wave.NextTotalCount)
            {
                wave.NextTotalCount = now + 5_000;
                wave.Total = CountRealmBots(bracket.RegionId, realm);
            }
            return IsTooFew(wave.Total);
        }
    }

    public static bool IsTooFew(int realmBotsInside) => realmBotsInside < MinimumWave;

    private static int CountRealmBots(ushort regionId, eRealm realm) =>
        AutonomousBotRegistry.Snapshot().Count(other => other.IsAlive && other.Realm == realm &&
            other.CurrentRegionID == regionId);

    /// <summary>A wave goes in at this many gathered: three quarters of the realm's bots inside, at least <see cref="MinimumWave"/>.</summary>
    public static int WaveSize(int realmBotsInside) => Math.Max(MinimumWave, (realmBotsInside * 3 + 3) / 4);

    // Owner 2026-10-27: waves went in after the four-minute wait with eight bots against 20-27 guards and were spent
    // within minutes. After the wait a wave needs twelve, or the whole wave size when that is smaller.
    public const int PatientWave = 12;

    public static int PatientSize(int realmBotsInside) => Math.Min(PatientWave, WaveSize(realmBotsInside));

    /// <summary>
    /// True while this bot should gather at <paramref name="staging"/> instead of assaulting; false when its realm's
    /// wave is going in (or no staging point could be found), so the ordinary assault runs.
    /// </summary>
    public static bool ShouldGather(GameBot bot, BattlegroundBrackets.Bracket bracket, AbstractGameKeep central, out Vector3 staging,
        out string progress)
    {
        staging = default; progress = string.Empty;
        // Gates down: everyone goes for the lord. In the owner's 2026-10-14 session both gates of Dun Abermenai stood
        // broken for over an hour at a time while the realms kept gathering for waves, and the lord was never touched.
        if (!central.Doors.Values.Any(door => door.IsAlive && door.IsAttackableDoor && door.State == eDoorState.Closed))
            return false;
        long now = GameLoop.GameLoopTime;
        Wave wave = Waves.GetOrAdd((bracket.RegionId, bot.Realm), _ => NewWave(now));
        lock (wave)
        {
            wave.Staging ??= StagingPoint(bot, bracket, central);
            if (!wave.Staging.HasValue) return false;
            staging = wave.Staging.Value;
            if (now >= wave.NextCount)
            {
                wave.NextCount = now + 5_000;
                var keepPoint = new Point3D(central.X, central.Y, central.Z);
                var stagePoint = new Point3D((int)staging.X, (int)staging.Y, (int)staging.Z);
                GameBot[] realmBots = AutonomousBotRegistry.Snapshot().Where(other => other.IsAlive && other.Realm == bot.Realm &&
                    other.CurrentRegionID == bracket.RegionId).ToArray();
                wave.Total = realmBots.Length;
                wave.Gathered = realmBots.Count(other => other.IsWithinRadius(stagePoint, GatheredRadius));
                wave.NearKeep = realmBots.Count(other => other.IsWithinRadius(keepPoint, 2_500));
            }
            if (wave.Going)
            {
                if (now - wave.GoingSince >= WaveSpentCheckMilliseconds && wave.NearKeep < WaveSpentNearKeep)
                {
                    wave.Going = false;
                    wave.GatherSince = now;
                    Log.Info($"BG_WAVE_SPENT battleground={bracket.Name} realm={GlobalConstants.RealmToName(bot.Realm)} " +
                             $"nearKeep={wave.NearKeep} inside={wave.Total}");
                    // A spent wave gathers again. The call stays until the keep is taken, the thirty
                    // minutes are over, or no participant is left in the region.
                    progress = "wave spent; gathering again";
                    return true;
                }
                else return false;
            }
            int needed = WaveSize(wave.Total);
            bool patient = now - wave.GatherSince >= GatherPatienceMilliseconds && wave.Gathered >= PatientSize(wave.Total);
            if (wave.Gathered >= needed || patient)
            {
                RecordParticipants(wave, bracket, bot.Realm, central, wave.Staging);
                wave.Going = true;
                wave.GoingSince = now;
                Log.Info($"BG_WAVE_ASSAULT battleground={bracket.Name} realm={GlobalConstants.RealmToName(bot.Realm)} keep=\"{central.Name}\" " +
                         $"gathered={wave.Gathered} needed={needed} inside={wave.Total} minutes={(now - wave.GatherSince) / 60_000.0:0.0}");
                return false;
            }
            progress = $"{wave.Gathered}/{needed} gathered";
            return true;
        }
    }

    /// <summary>On the realm's side of the keep: from the keep toward the realm's field arrival, on the navmesh.</summary>
    private static Vector3? StagingPoint(GameBot bot, BattlegroundBrackets.Bracket bracket, AbstractGameKeep central)
    {
        if (FixedStaging.TryGetValue(bracket.RegionId, out Vector3 fixedPoint))
            return fixedPoint;
        GameLocation arrival = BattlegroundBrackets.BotArrival(bracket, bot.Realm);
        if (arrival == null) return null;
        Vector3 keep = new(central.X, central.Y, central.Z);
        Vector3 toward = new Vector3(arrival.X, arrival.Y, arrival.Z) - keep;
        float length = toward.Length();
        if (length < 1) return null;
        Vector3 raw = keep + toward / length * Math.Min(StagingDistance, length * 0.8f);
        Zone zone = WorldMgr.GetRegion(bracket.RegionId)?.GetZone((int)raw.X, (int)raw.Y);
        IPathfindingMgr nav = PathfindingProvider.Instance;
        if (zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone)) return null;
        return nav.GetClosestPoint(zone, raw, 600, 600, 2_000, nav.DefaultFilters);
    }
}
