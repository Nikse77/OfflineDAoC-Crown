using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS;

/// <summary>
/// Owner 2026-12-07 (relic raid plan, base A): a raid's army is a siege event of this layer. Its attackers are exactly the
/// groups the raid core reserved, the roster is closed from the start, and the opening muster at the realm's portal keep
/// marches when every group is there; at the deadline it extends only after a new arrival, else the raid fails.
/// </summary>
public static partial class AutonomousRvrEventLayer
{
    /// <summary>Opens the raid's event on a relic keep with its reserved groups (force id and bot count, the organizer first).</summary>
    public static bool StartRaidEvent(LiveObjective target, eRealm attacker, string raidId,
        IReadOnlyList<(string ForceId, int Members)> groups, long now, out string reason)
    {
        lock (Sync)
        {
            if (target == null || !target.IsRelicKeep || attacker is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia) ||
                target.OwningRealm == attacker || string.IsNullOrEmpty(raidId) || groups == null || groups.Count == 0)
            {
                reason = "A relic raid needs an enemy relic keep, an attacking realm and its groups.";
                return false;
            }
            if (Events.ContainsKey(target.Id))
            {
                reason = "This relic keep already has an event.";
                return false;
            }
            long muster = Math.Max(1, RaidProperties.RAID_MUSTER_MINUTES) * 60_000L;
            var active = new ActiveEvent
            {
                TargetId = target.Id, Target = target, AttackerRealm = attacker, DefenderRealm = target.OwningRealm,
                RelicKeep = true, Forced = true, CreatedTick = now, RaidId = raidId, RosterClosed = true,
                ExpiresTick = now + muster + RealmEventPolicy.RecruitmentMilliseconds,
            };
            // Insertion order makes the first group (the King's) the organizer of the coalition.
            foreach ((string forceId, int members) in groups)
                active.Attackers[forceId] = members;
            active.Marching = false;
            active.MusterDeadlineTick = now + muster;
            Events[target.Id] = active;
            RealmEventNotices.Queue(target.Id, attacker, $"The relic raid gathers at the portal keep, then marches on {Place(target.Name)}!");
            RealmEventRecords.Begin(target.Id, target.Name, "Relic raid", GlobalConstants.RealmToName(attacker),
                $"Relic raid {raidId}: {groups.Count} groups, {groups.Sum(g => g.Members)} bots muster at the portal keep");
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
            if (log.IsInfoEnabled) log.Info($"RAID_EVENT_STARTED raid={raidId} target={target.Id} keep=\"{target.Name}\" " +
                $"attacker={GlobalConstants.RealmToName(attacker)} groups={groups.Count} bots={groups.Sum(g => g.Members)} musterMinutes={muster / 60_000}");
            reason = null;
            return true;
        }
    }

    public enum RaidLegKind
    {
        March,
        Muster,
    }

    /// <summary>Owner 2026-12-07 (C4d): a raid leg, a destination at any point with its kind; the sequence tells legs apart.</summary>
    public sealed record RaidLeg(int Sequence, RaidLegKind Kind, string Name, ushort Region, int X, int Y, int Z);

    /// <summary>What the raid core reads of its current leg: the march arrived, and the groups whose leader is at a muster.</summary>
    public sealed record RaidLegStatus(int Sequence, RaidLegKind Kind, bool Arrived, int GroupsPresent, int GroupsAssigned, string[] PresentForces);

    /// <summary>A march leg is reached within this distance of its point (the leader, once the column has closed up).</summary>
    public const int RaidLegArrivalRadius = 1_500;

    /// <summary>A bot within this distance of a muster leg's point is at the muster (as the siege muster's follower radius).</summary>
    public const int RaidLegMusterRadius = 600;

    /// <summary>Whether a bot stands at the leg's point. Pure.</summary>
    public static bool IsAtRaidLeg(bool sameRegion, float distance, RaidLegKind kind) =>
        sameRegion && distance <= (kind == RaidLegKind.Muster ? RaidLegMusterRadius : RaidLegArrivalRadius);

    private static ActiveEvent RaidEvent(string raidId) =>
        raidId == null ? null : Events.Values.FirstOrDefault(entry => entry.RaidId == raidId);

    /// <summary>Gives the raid a new leg. A muster leg starts a fresh attendance; a march leg walks behind a newly elected leader.</summary>
    public static bool SetRaidLeg(string raidId, RaidLegKind kind, string name, ushort region, int x, int y, int z, long now)
    {
        lock (Sync)
        {
            ActiveEvent active = RaidEvent(raidId);
            if (active == null)
                return false;
            active.RaidLegSequence++;
            active.RaidLeg = new RaidLeg(active.RaidLegSequence, kind, name, region, x, y, z);
            active.RaidLegArrivedTick = 0;
            active.Marching = true;
            active.MarchLeader = null;
            if (kind == RaidLegKind.Muster)
                active.Mustered.Clear();
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
            if (log.IsInfoEnabled) log.Info($"RAID_LEG raid={raidId} target={active.TargetId} leg={active.RaidLegSequence} kind={kind} " +
                $"place=\"{name}\" region={region} at={x},{y},{z}");
            return true;
        }
    }

    /// <summary>Ends the raid's leg: its groups go back to the siege of the keep.</summary>
    public static void ClearRaidLeg(string raidId)
    {
        lock (Sync)
        {
            ActiveEvent active = RaidEvent(raidId);
            if (active != null)
                active.RaidLeg = null;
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
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
            if (log.IsInfoEnabled) log.Info($"RAID_LEG_ARRIVED raid={active.RaidId} leg={active.RaidLeg.Sequence} place=\"{active.RaidLeg.Name}\"");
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
                present.Length, active.Attackers.Count, present);
        }
    }

    /// <summary>The raid's muster deadline: march, extend after a new arrival, or fail. Called under Sync.</summary>
    private static void DecideRaidMusterDeadline(ActiveEvent active, long nowTick)
    {
        int present = MusteredGroupLeaders(active, nowTick).Count;
        var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
        switch (DecideRaidMuster(AllAssignedGroupsMustered(active, nowTick), present, active.RaidGroupsAtLastDeadline,
                    active.MusterExtensions, RaidProperties.MusterExtensions, out int minutes))
        {
            case RaidMusterOutcome.March:
                GiveMarchOrder(active, nowTick, "relic raid: every assigned group is at the muster");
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
