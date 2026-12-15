using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS;

/// <summary>
/// Owner 2026-12-07 (relic raid plan, base A): a raid's army is a siege event of this layer. Its attackers are exactly the
/// groups the raid core reserved, the roster is closed from the start, and the opening muster at the realm's portal keep
/// marches when every group is there or at most raid_muster_missing_groups are missing; at the deadline a larger shortfall
/// extends only after a new arrival, else the raid fails.
/// Owner 2026-12-11 (dragon raid, C3): the target may also be a boss instead of a relic keep. The raid then gives the muster
/// site and the first march leg itself, and sends the army at the boss with an engage leg.
/// </summary>
public static partial class AutonomousRvrEventLayer
{
    /// <summary>
    /// Opens the raid's event with its reserved groups (force id and bot count, the organizer first): on an enemy relic keep, or
    /// (owner 2026-12-11, dragon raid C3) on a boss when the raid gives its muster site and first march leg.
    /// </summary>
    public static bool StartRaidEvent(LiveObjective target, eRealm attacker, string raidId,
        IReadOnlyList<(string ForceId, int Members)> groups, long now, out string reason,
        ArmyMusterPoints.Site musterSite = null, RaidLeg marchLeg = null, string objectName = null)
    {
        lock (Sync)
        {
            bool relic = target?.IsRelicKeep == true;
            bool boss = target != null && IsBossRaidTarget(relic, musterSite != null, marchLeg != null);
            if (target == null || !(relic || boss) || attacker is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia) ||
                relic && target.OwningRealm == attacker || string.IsNullOrEmpty(raidId) || groups == null || groups.Count == 0)
            {
                reason = musterSite == null && marchLeg == null
                    ? "A relic raid needs an enemy relic keep, an attacking realm and its groups."
                    : "A raid on a boss needs the boss, its muster site, its march leg, an attacking realm and its groups.";
                return false;
            }
            if (Events.ContainsKey(target.Id))
            {
                reason = boss ? "This raid target already has an event." : "This relic keep already has an event.";
                return false;
            }
            long muster = Math.Max(1, RaidProperties.RAID_MUSTER_MINUTES) * 60_000L;
            var active = new ActiveEvent
            {
                TargetId = target.Id, Target = target, AttackerRealm = attacker, DefenderRealm = target.OwningRealm,
                RelicKeep = relic, Forced = true, CreatedTick = now, RaidId = raidId, RosterClosed = true,
                ExpiresTick = now + muster + RealmEventPolicy.RecruitmentMilliseconds,
                BossTarget = boss, MusterSite = boss ? musterSite : null, MarchLeg = boss ? marchLeg : null,
            };
            // Insertion order makes the first group (the King's) the organizer of the coalition.
            foreach ((string forceId, int members) in groups)
                active.Attackers[forceId] = members;
            active.Marching = false;
            active.MusterDeadlineTick = now + muster;
            Events[target.Id] = active;
            // Owner 2026-12-13: a relic raid names the relic it is after, not only the keep.
            string recordName = relic && !string.IsNullOrWhiteSpace(objectName) ? $"{target.Name} — {objectName}" : target.Name;
            if (boss)
            {
                RealmEventNotices.Queue(target.Id, attacker, $"The raid gathers at {musterSite.Name}, then marches on {target.Name}!");
                RealmEventRecords.Begin(target.Id, recordName, "Raid", GlobalConstants.RealmToName(attacker),
                    $"Raid {raidId}: {groups.Count} groups, {groups.Sum(g => g.Members)} bots muster at {musterSite.Name}");
            }
            else
            {
                RealmEventNotices.Queue(target.Id, attacker, $"The relic raid gathers at the portal keep, then marches on {Place(target.Name)}!");
                RealmEventRecords.Begin(target.Id, recordName, "Relic raid", GlobalConstants.RealmToName(attacker),
                    $"Relic raid {raidId}: {(string.IsNullOrWhiteSpace(objectName) ? "the relic" : objectName)} at {target.Name}; " +
                    $"{groups.Count} groups, {groups.Sum(g => g.Members)} bots muster at the portal keep");
            }
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
            if (log.IsInfoEnabled) log.Info($"RAID_EVENT_STARTED raid={raidId} target={target.Id} keep=\"{target.Name}\" " +
                $"attacker={GlobalConstants.RealmToName(attacker)} groups={groups.Count} bots={groups.Sum(g => g.Members)} musterMinutes={muster / 60_000}" +
                (boss ? $" boss=True muster=\"{musterSite.Name}\" march=\"{marchLeg.Name}\"" : ""));
            reason = null;
            return true;
        }
    }

    /// <summary>
    /// Owner 2026-12-11 (dragon raid, C3): a raid target that is not a relic keep is a boss, and only with the muster site and the
    /// first march leg the raid gives (the siege layer has no keep to take them from). Pure.
    /// </summary>
    public static bool IsBossRaidTarget(bool relicKeep, bool hasMusterSite, bool hasMarchLeg) =>
        !relicKeep && hasMusterSite && hasMarchLeg;

    /// <summary>Owner 2026-12-08: adds a group to a running raid's attackers (the relic carrier's group from outside the raid).</summary>
    public static bool AddRaidForce(string raidId, string forceId, int members)
    {
        if (string.IsNullOrEmpty(raidId) || string.IsNullOrEmpty(forceId))
            return false;
        lock (Sync)
        {
            ActiveEvent active = Events.Values.FirstOrDefault(entry => entry.RaidId == raidId);
            if (active == null)
                return false;
            active.Attackers[forceId] = members;
            return true;
        }
    }

    public enum RaidLegKind
    {
        March,
        Muster,
        /// <summary>Owner 2026-12-11 (dragon raid, C3): the army attacks the boss the leg follows.</summary>
        Engage,
    }

    /// <summary>
    /// Owner 2026-12-07 (C4d): a raid leg, a destination at any point with its kind; the sequence tells legs apart.
    /// Owner 2026-12-12: <paramref name="AtKeep"/> marks a leg that ends at a keep (relic keep, portal outpost, border keep, home
    /// shrine): its travel is the keep approach as before. Any other leg goes to the placeholder's own point (GoesToExactPoint).
    /// </summary>
    public sealed record RaidLeg(int Sequence, RaidLegKind Kind, string Name, ushort Region, int X, int Y, int Z, GameLiving Follow = null,
        bool CarrierToPoint = false, bool AtKeep = false, long HoldMilliseconds = 0, bool NoKeepApproach = false,
        int ArrivalRadius = RaidLegArrivalRadius);

    /// <summary>
    /// Owner 2026-12-12: a leg that does not end at a keep is walked to its placeholder's point. The keep approach stopped on its
    /// 1,800-unit ring, outside the 1,500 units that reach a leg: the first dragon raid stood 1,800 units from "before Golestandt's
    /// lair" for good. An engage leg goes to the boss itself too (owner 2026-12-12): the rings could stop at 3,200, outside the
    /// RaidEngageRadius; walking to the boss, every raider attacks it once within that radius, before reaching it. Pure.
    /// </summary>
    public static bool GoesToExactPoint(RaidLeg leg) => leg != null && !leg.AtKeep;

    /// <summary>Owner 2026-12-07 (C5a): the last leg leads to the home shrine; its relic carrier walks onto the point (the pad), not only near it.</summary>
    public static bool SetRaidCarrierLeg(string raidId, string name, ushort region, int x, int y, int z, long now)
    {
        if (!SetRaidLeg(raidId, RaidLegKind.March, name, region, x, y, z, now, atKeep: true))
            return false;
        lock (Sync)
        {
            ActiveEvent active = RaidEvent(raidId);
            if (active?.RaidLeg == null)
                return false;
            active.RaidLeg = active.RaidLeg with { CarrierToPoint = true };
            return true;
        }
    }

    /// <summary>
    /// Owner 2026-12-11 (dragon raid, C3): the army attacks a boss. The leg's point follows the boss as an escort leg follows its
    /// person; every raid bot within <see cref="RaidEngageRadius"/> of the boss takes it as its target when it fights nothing else.
    /// </summary>
    public static bool SetRaidEngageLeg(string raidId, string name, GameLiving boss, long now)
    {
        if (boss == null)
            return false;
        lock (Sync)
        {
            ActiveEvent active = RaidEvent(raidId);
            if (active == null)
                return false;
            InstallRaidLeg(active, RaidLegKind.Engage, name, boss.CurrentRegionID, boss.X, boss.Y, boss.Z, boss);
            return true;
        }
    }

    /// <summary>A raid bot this near the boss of an engage leg attacks it (the army column's assist radius).</summary>
    public const int RaidEngageRadius = 2_500;

    /// <summary>
    /// Whether a raid bot takes the engage leg's boss as its target: in the boss's region, within <see cref="RaidEngageRadius"/>,
    /// allowed to attack it, and not already fighting (adds or enemies first, then the boss). Pure.
    /// </summary>
    public static bool EngagesRaidBoss(bool sameRegion, float distance, bool allowed, bool fighting) =>
        sameRegion && distance <= RaidEngageRadius && allowed && !fighting;

    /// <summary>An escort leg's point moves with the person it follows once they are this far from it (or in another region).</summary>
    public const int EscortRefreshDistance = 500;

    /// <summary>Whether the escort leg's point must move to the followed person. Pure.</summary>
    public static bool EscortPointMoved(bool sameRegion, float distance) => !sameRegion || distance > EscortRefreshDistance;

    /// <summary>Whether the leader the raid set still heads the column: alive and in the world. Pure.</summary>
    public static bool RaidLeaderStands(bool alive, bool inWorld) => alive && inWorld;

    /// <summary>
    /// Owner 2026-12-07 (C4e, M3): a player carrying the relic leads as the one escorted. The march leg follows them: the
    /// column, headed by its elected bot, walks to them and keeps with them.
    /// </summary>
    public static bool SetRaidEscortLeg(string raidId, string name, GameLiving follow, long now)
    {
        if (follow == null)
            return false;
        if (!SetRaidLeg(raidId, RaidLegKind.March, name, follow.CurrentRegionID, follow.X, follow.Y, follow.Z, now))
            return false;
        lock (Sync)
        {
            ActiveEvent active = RaidEvent(raidId);
            if (active?.RaidLeg == null)
                return false;
            active.RaidLeg = active.RaidLeg with { Follow = follow };
            return true;
        }
    }

    /// <summary>Moves an escort leg's point to its person when they have moved far enough. Called under Sync.</summary>
    private static void RefreshEscortLeg(ActiveEvent active)
    {
        RaidLeg leg = active.RaidLeg;
        GameLiving follow = leg?.Follow;
        if (follow == null || !follow.IsAlive || follow.ObjectState != GameObject.eObjectState.Active)
            return;
        bool sameRegion = follow.CurrentRegionID == leg.Region;
        float distance = sameRegion ? System.Numerics.Vector2.Distance(new(follow.X, follow.Y), new(leg.X, leg.Y)) : float.MaxValue;
        if (!EscortPointMoved(sameRegion, distance))
            return;
        active.RaidLeg = leg with { Region = follow.CurrentRegionID, X = follow.X, Y = follow.Y, Z = follow.Z };
        active.RaidLegArrivedTick = 0;
    }

    /// <summary>Owner 2026-12-07 (C4e, D-B c): sets the head of the raid's column (the bot carrying the relic); null gives it back to the succession.</summary>
    public static bool SetRaidArmyLeader(string raidId, GameBot leader, string forceId)
    {
        lock (Sync)
        {
            ActiveEvent active = RaidEvent(raidId);
            if (active == null)
                return false;
            active.RaidArmyLeader = leader;
            if (leader != null && !string.IsNullOrEmpty(forceId) && active.Attackers.ContainsKey(forceId))
                active.Mustered[leader.DatabaseID] = (forceId, GameLoop.GameLoopTime, leader, new(leader.X, leader.Y, leader.Z));
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
            if (log.IsInfoEnabled) log.Info($"RAID_ARMY_LEADER raid={raidId} leader=\"{leader?.Name}\" force={forceId}");
            return true;
        }
    }

    /// <summary>What the raid core reads of its current leg: the march arrived, and the groups whose leader is at a muster.</summary>
    public sealed record RaidLegStatus(int Sequence, RaidLegKind Kind, bool Arrived, int GroupsPresent, int GroupsAssigned, string[] PresentForces,
        long HoldUntilTick = 0);

    /// <summary>A march leg is reached within this distance of its point (the leader, once the column has closed up).</summary>
    public const int RaidLegArrivalRadius = 1_500;

    /// <summary>Owner 2026-12-14: the dragon raid's legs stop on their marker, not 1,500 units short of it; the relic raid keeps
    /// <see cref="RaidLegArrivalRadius"/>.</summary>
    public const int RaidLegMarkerArrivalRadius = 150;

    /// <summary>A bot within this distance of a muster leg's point is at the muster (as the siege muster's follower radius).</summary>
    public const int RaidLegMusterRadius = 600;

    /// <summary>Whether a bot stands at the leg's point. Pure.</summary>
    public static bool IsAtRaidLeg(bool sameRegion, float distance, RaidLegKind kind, int radius = RaidLegArrivalRadius) =>
        sameRegion && distance <= (kind == RaidLegKind.Muster ? RaidLegMusterRadius : radius);

    /// <summary>The relic carrier stops walking to the home pad within this distance of it, height included.</summary>
    public const int CarrierPadStopDistance = 150;

    /// <summary>
    /// Whether the relic carrier still walks on to the home pad. Pure. Owner 2026-12-09: the distance counts the height; Yselisbeth
    /// stood on the stairs 120 units from the Castle Excalibur pad on the map but 541 below it, out of the 250 units the deposit needs.
    /// </summary>
    public static bool CarrierWalksOnToPad(bool sameRegion, float distance) => sameRegion && distance > CarrierPadStopDistance;

    private static ActiveEvent RaidEvent(string raidId) =>
        raidId == null ? null : Events.Values.FirstOrDefault(entry => entry.RaidId == raidId);

    /// <summary>Gives the raid a new leg. A muster leg starts a fresh attendance; a march leg walks behind a newly elected leader.</summary>
    public static bool SetRaidLeg(string raidId, RaidLegKind kind, string name, ushort region, int x, int y, int z, long now,
        bool atKeep = false, long holdMilliseconds = 0, bool noKeepApproach = false, int arrivalRadius = RaidLegArrivalRadius)
    {
        lock (Sync)
        {
            ActiveEvent active = RaidEvent(raidId);
            if (active == null)
                return false;
            InstallRaidLeg(active, kind, name, region, x, y, z, null, atKeep, holdMilliseconds, noKeepApproach, arrivalRadius);
            return true;
        }
    }

    /// <summary>Gives the raid's event a new leg (the march order's first leg, or the raid core's next one). Called under Sync.</summary>
    private static void InstallRaidLeg(ActiveEvent active, RaidLegKind kind, string name, ushort region, int x, int y, int z, GameLiving follow,
        bool atKeep = false, long holdMilliseconds = 0, bool noKeepApproach = false, int arrivalRadius = RaidLegArrivalRadius)
    {
        active.RaidLegSequence++;
        active.RaidLeg = new RaidLeg(active.RaidLegSequence, kind, name, region, x, y, z, follow, AtKeep: atKeep,
            HoldMilliseconds: Math.Max(0, holdMilliseconds), NoKeepApproach: noKeepApproach, ArrivalRadius: arrivalRadius);
        active.RaidLegArrivedTick = 0;
        active.RaidLegHoldUntilTick = 0;
        active.Marching = true;
        active.MarchLeader = null;
        if (kind == RaidLegKind.Muster)
            active.Mustered.Clear();
        var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
        if (log.IsInfoEnabled) log.Info($"RAID_LEG raid={active.RaidId} target={active.TargetId} leg={active.RaidLegSequence} kind={kind} " +
            $"place=\"{name}\" region={region} at={x},{y},{z} holdSeconds={active.RaidLeg.HoldMilliseconds / 1000} " +
            $"arrivalRadius={active.RaidLeg.ArrivalRadius}");
    }

    /// <summary>Ends the raid's leg: its groups go back to the siege of the keep.</summary>
    public static void ClearRaidLeg(string raidId)
    {
        lock (Sync)
        {
            ActiveEvent active = RaidEvent(raidId);
            if (active != null)
            {
                active.RaidLeg = null;
                active.RaidLegArrivedTick = 0;
                active.RaidLegHoldUntilTick = 0;
            }
        }
    }

    /// <summary>The march leader reached a march leg with its column.</summary>
    public static void ReportRaidLegArrived(string targetId, long nowTick)
    {
        lock (Sync)
        {
            if (!Events.TryGetValue(targetId, out var active) || active.RaidLeg?.Kind != RaidLegKind.March || active.RaidLegArrivedTick != 0)
                return;
            active.RaidLegArrivedTick = nowTick;
            active.RaidLegHoldUntilTick = active.RaidLeg.HoldMilliseconds > 0
                ? nowTick + active.RaidLeg.HoldMilliseconds : 0;
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
            if (log.IsInfoEnabled) log.Info($"RAID_LEG_ARRIVED raid={active.RaidId} leg={active.RaidLeg.Sequence} place=\"{active.RaidLeg.Name}\" " +
                $"holdSeconds={active.RaidLeg.HoldMilliseconds / 1000} arrivalRadius={active.RaidLeg.ArrivalRadius}");
        }
    }

    /// <summary>A raid bot at (or away from) a muster leg's point.</summary>
    public static void ReportRaidLegAttendance(string targetId, string forceId, GameBot bot, bool inPosition, long nowTick)
    {
        if (bot == null)
            return;
        lock (Sync)
        {
            if (!Events.TryGetValue(targetId, out var active) || active.RaidLeg?.Kind != RaidLegKind.Muster ||
                !active.Attackers.ContainsKey(forceId))
                return;
            if (inPosition) active.Mustered[bot.DatabaseID] = (forceId, nowTick, bot, new(bot.X, bot.Y, bot.Z));
            else active.Mustered.Remove(bot.DatabaseID);
        }
    }

    /// <summary>The raid's current leg as the raid core sees it; null without a leg.</summary>
    public static RaidLegStatus GetRaidLegStatus(string raidId, long nowTick)
    {
        lock (Sync)
        {
            ActiveEvent active = RaidEvent(raidId);
            if (active?.RaidLeg == null)
                return null;
            string[] present = active.RaidLeg.Kind == RaidLegKind.Muster ? MusteredGroupLeaders(active, nowTick).ToArray() : [];
            return new RaidLegStatus(active.RaidLeg.Sequence, active.RaidLeg.Kind, active.RaidLegArrivedTick != 0,
                present.Length, active.Attackers.Count, present, active.RaidLegHoldUntilTick);
        }
    }

    /// <summary>What the raid core reads of its event: the siege battle and the march order, and the groups still in it.</summary>
    public sealed record RaidEventInfo(string TargetId, bool BattleStarted, long BattleStartedTick, long MarchTick, string[] Forces,
        bool Marching = false, long MusterDeadlineTick = 0);

    /// <summary>
    /// Owner 2026-12-08: a group assigned to a raid is never put out of it before the raid leaves its muster (no wipe, no leaderless
    /// end): true while the force is an attacker of a raid's event that has not marched yet.
    /// </summary>
    public static bool IsRaidForceBeforeDeparture(string forceId)
    {
        if (string.IsNullOrEmpty(forceId))
            return false;
        lock (Sync)
            return Events.Values.Any(active => KeepsRaidForce(active.RaidId != null, active.Marching, active.Attackers.ContainsKey(forceId)));
    }

    /// <summary>A raid keeps its assigned group whatever happens to it until the march order. Pure.</summary>
    public static bool KeepsRaidForce(bool raidEvent, bool marching, bool assigned) => raidEvent && assigned && !marching;

    public static RaidEventInfo GetRaidEventInfo(string raidId)
    {
        lock (Sync)
        {
            ActiveEvent active = RaidEvent(raidId);
            return active == null ? null : new RaidEventInfo(active.TargetId, active.BattleStarted, active.BattleStartedTick,
                active.RaidMarchTick, active.Attackers.Keys.ToArray(), active.Marching, active.MusterDeadlineTick);
        }
    }

    /// <summary>The region of the leg a raid force is on, for its frontier passage (C6); null when it is on no raid leg.</summary>
    public static ushort? RaidLegRegion(string forceId)
    {
        if (string.IsNullOrEmpty(forceId))
            return null;
        lock (Sync)
            return Events.Values.FirstOrDefault(active => active.RaidId != null && active.RaidLeg != null &&
                                                          active.Attackers.ContainsKey(forceId))?.RaidLeg.Region;
    }

    /// <summary>Ends the raid's event (success or failure); the raid core releases its groups on the next pulse.</summary>
    public static bool EndRaidEvent(string raidId, bool success, string reason, long nowTick)
    {
        lock (Sync)
        {
            ActiveEvent active = RaidEvent(raidId);
            if (active == null)
                return false;
            active.RaidSuccess = success;
            EndEvent(active, nowTick, reason, success ? active.AttackerRealm : active.DefenderRealm);
            return true;
        }
    }

    /// <summary>
    /// Owner 2026-12-15: before the deadline, an opening muster that has missed at least one and at most raid_muster_missing_groups
    /// groups for <see cref="RaidMusterToleranceMilliseconds"/> marches with those present, as the deadline would. Called under Sync.
    /// </summary>
    private static void CheckRaidMusterTolerance(ActiveEvent active, long nowTick)
    {
        HashSet<string> presentForces = MusteredGroupLeaders(active, nowTick);
        int present = presentForces.Count;
        int assigned = active.Attackers.Count;
        active.RaidMusterToleranceSince = RaidMusterToleranceSince(assigned, present, RaidProperties.RAID_MUSTER_MISSING_GROUPS,
            active.RaidMusterToleranceSince, nowTick);
        if (!RaidMusterToleranceElapsed(active.RaidMusterToleranceSince, nowTick))
            return;
        string[] missingForces = active.Attackers.Keys
            .Where(force => !presentForces.Contains(force))
            .OrderBy(force => force, StringComparer.Ordinal)
            .ToArray();
        MarchWithPresentGroups(active, nowTick, present, assigned, missingForces,
            $"tolerance-{RaidMusterToleranceMilliseconds / 60_000}min");
    }

    /// <summary>The opening muster marches with the groups present; the missing ones leave the raid and return to ordinary RvR. Called under Sync.</summary>
    private static void MarchWithPresentGroups(ActiveEvent active, long nowTick, int present, int assigned, string[] missingForces,
        string why)
    {
        foreach (string forceId in missingForces)
            RemoveForceFromEvent(active, forceId);
        SyncCoalition(active);
        var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
        if (log.IsInfoEnabled)
            log.Info($"RAID_MUSTER_LEAVES_WITHOUT raid={active.RaidId} target={active.TargetId} " +
                $"present={present}/{assigned} missing={string.Join(',', missingForces)} reason={why}");
        GiveMarchOrder(active, nowTick,
            $"relic raid: {present} of {assigned} groups at the muster, {missingForces.Length} left behind");
        foreach (string forceId in missingForces)
            RaidLifecycle.QueueForceRelease(forceId, "missing at the raid muster");
    }

    /// <summary>The raid's muster deadline: march with every group or within tolerance, extend after a new arrival, or fail. Called under Sync.</summary>
    private static void DecideRaidMusterDeadline(ActiveEvent active, long nowTick)
    {
        HashSet<string> presentForces = MusteredGroupLeaders(active, nowTick);
        int present = presentForces.Count;
        int assigned = active.Attackers.Count;
        string[] missingForces = active.Attackers.Keys
            .Where(force => !presentForces.Contains(force))
            .OrderBy(force => force, StringComparer.Ordinal)
            .ToArray();
        var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
        switch (DecideRaidMuster(AllAssignedGroupsMustered(active, nowTick), assigned, present, active.RaidGroupsAtLastDeadline,
                    RaidProperties.RAID_MUSTER_MISSING_GROUPS, active.MusterExtensions, RaidProperties.MusterExtensions, out int minutes))
        {
            case RaidMusterOutcome.March:
                GiveMarchOrder(active, nowTick, "relic raid: every assigned group is at the muster");
                break;
            case RaidMusterOutcome.MarchWithPresent:
                MarchWithPresentGroups(active, nowTick, present, assigned, missingForces, "deadline");
                break;
            case RaidMusterOutcome.Extend:
                active.RaidGroupsAtLastDeadline = present;
                active.MusterExtended = true;
                active.MusterExtensions++;
                active.MusterDeadlineTick = nowTick + minutes * 60_000L;
                active.ExpiresTick = Math.Max(active.ExpiresTick, active.MusterDeadlineTick + RealmEventPolicy.RecruitmentMilliseconds);
                if (log.IsInfoEnabled) log.Info($"RAID_MUSTER_EXTENDED raid={active.RaidId} target={active.TargetId} " +
                    $"groups={present}/{active.Attackers.Count} minutes={minutes} extension={active.MusterExtensions}");
                break;
            default:
                RealmEventNotices.Queue(active.TargetId, active.AttackerRealm, "The relic raid failed: not every group reached the muster.");
                EndEvent(active, nowTick, $"Rally failed: relic raid muster, {present} of {active.Attackers.Count} groups reached the portal keep");
                break;
        }
    }
}
