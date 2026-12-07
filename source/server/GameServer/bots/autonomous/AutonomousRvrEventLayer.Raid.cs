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
