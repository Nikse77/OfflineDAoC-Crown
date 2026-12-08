using System.Collections.Concurrent;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-07: the end of a raid. The siege layer queues it under its own lock; the coordinator's pulse runs it
    /// outside every lock, releasing the raid's groups (not disbanded) and freeing the raid slot with its wait.
    /// </summary>
    public static class RaidLifecycle
    {
        private static readonly ConcurrentQueue<(string RaidId, bool Success, string Reason)> Pending = new();
        // Owner 2026-12-08: raids stopped from the dashboard end with no wait before the next raid (as the expeditions' STOP).
        private static readonly ConcurrentDictionary<string, byte> Stopped = new();

        public static void MarkStopped(string raidId)
        {
            if (!string.IsNullOrEmpty(raidId))
                Stopped[raidId] = 0;
        }

        /// <summary>Takes the stop mark back: the raid had already ended on its own before the dashboard's STOP.</summary>
        public static void UnmarkStopped(string raidId)
        {
            if (!string.IsNullOrEmpty(raidId))
                Stopped.TryRemove(raidId, out _);
        }

        public static void QueueEnd(string raidId, bool success, string reason)
        {
            if (!string.IsNullOrEmpty(raidId))
                Pending.Enqueue((raidId, success, reason));
        }

        /// <summary>Runs the queued ends; called by the coordinator's pulse outside its lock.</summary>
        public static void Pulse()
        {
            while (Pending.TryDequeue(out var end))
                End(end.RaidId, end.Success, end.Reason);
        }

        public static void End(string raidId, bool success, string reason)
        {
            Group[] groups = RaidRoster.GroupsOf(raidId);
            foreach (Group group in groups)
                AutonomousBotGroupCoordinator.ReleaseRaidGroup(group, reason);
            bool stopped = Stopped.TryRemove(raidId, out _);
            if (stopped)
                RaidSlot.Abort();
            else
                RaidSlot.End(success);
            RelicRaid.Forget(raidId);
            var log = DOL.Logging.LoggerManager.Create(typeof(RaidLifecycle));
            if (log.IsInfoEnabled)
                log.Info($"RAID_ENDED raid={raidId} success={success} stopped={stopped} groupsReleased={groups.Length} reason=\"{reason}\"");
        }
    }
}
