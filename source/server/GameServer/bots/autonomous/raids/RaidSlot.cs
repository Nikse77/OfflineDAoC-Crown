using System;

namespace DOL.GS
{
    public enum eRaidKind
    {
        Relic,
        /// <summary>Owner 2026-12-11 (dragon raid C5): the realm's army hunts its own realm's dragon.</summary>
        Dragon,
    }

    /// <summary>
    /// Owner 2026-12-07: one raid at a time on the whole server. The raid core takes the slot at the start and gives it
    /// back at the end; a success then holds the next raid for raid_cooldown_success_minutes, a failure for
    /// raid_cooldown_failure_minutes. A PvE expedition started from the dashboard also counts as a running raid.
    /// </summary>
    public static class RaidSlot
    {
        public sealed record Occupant(eRaidKind Kind, eRealm Realm, long StartedTick);

        private static readonly object Sync = new();
        private static Occupant _occupant;
        private static long _cooldownUntilTick;

        /// <summary>Game time in milliseconds; tests replace it.</summary>
        public static Func<long> Clock = () => GameLoop.GameLoopTime;

        /// <summary>Whether a PvE expedition is running; tests replace it.</summary>
        public static Func<bool> PveRaidRunning = () => AutonomousRealmRaid.AnyRunning;

        public static Occupant Current { get { lock (Sync) return _occupant; } }

        public static bool IsBusy => Current != null;

        /// <summary>Takes the slot, or explains in English why the raid cannot start.</summary>
        public static bool TryBegin(eRaidKind kind, eRealm realm, out string reason)
        {
            // Read outside the lock: AutonomousRealmRaid.Start checks IsBusy under its own lock, so no lock is held twice.
            bool pveRunning = PveRaidRunning();
            long now = Clock();
            lock (Sync)
            {
                if (_occupant != null)
                {
                    reason = $"A {_occupant.Kind.ToString().ToLowerInvariant()} raid of {GlobalConstants.RealmToName(_occupant.Realm)} is under way. Only one raid at a time.";
                    return false;
                }
                if (pveRunning)
                {
                    reason = "A PvE expedition is under way. Only one raid at a time.";
                    return false;
                }
                if (now < _cooldownUntilTick)
                {
                    reason = $"The next raid can start in {Math.Max(1, (_cooldownUntilTick - now + 59_999) / 60_000)} minute(s).";
                    return false;
                }
                _occupant = new Occupant(kind, realm, now);
                reason = null;
                return true;
            }
        }

        /// <summary>Gives the slot back and starts the wait before the next raid.</summary>
        public static void End(bool success)
        {
            long now = Clock();
            int minutes = success ? RaidProperties.RAID_COOLDOWN_SUCCESS_MINUTES : RaidProperties.RAID_COOLDOWN_FAILURE_MINUTES;
            lock (Sync)
            {
                if (_occupant == null)
                    return;
                _occupant = null;
                _cooldownUntilTick = now + Math.Max(0, minutes) * 60_000L;
            }
        }

        /// <summary>Gives the slot back with no wait: the raid could not start after all (recruitment or event refused).</summary>
        public static void Abort()
        {
            lock (Sync)
                _occupant = null;
        }

        /// <summary>Empties the slot and the wait; for tests only.</summary>
        public static void ResetForTests()
        {
            lock (Sync)
            {
                _occupant = null;
                _cooldownUntilTick = 0;
            }
        }
    }
}
