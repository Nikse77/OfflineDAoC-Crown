using System;
using System.Linq;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-07 (relic raid plan): sizes and times of the raids run by the raid core. The dashboard Options tab will
    /// set them; every value is read when it is needed, so a change applies to the next raid or phase.
    /// </summary>
    public static class RaidProperties
    {
        [ServerProperty("autonomous_rvr", "relic_raid_attackers", "Relic raid: level-50 bots of the attacking realm (groups of eight, the High King's group included). The raid starts only with all of them.", 80)]
        public static int RELIC_RAID_ATTACKERS;

        [ServerProperty("autonomous_rvr", "relic_raid_defenders", "Relic raid: level-50 bots of the relic's realm called to defend when the raid is seen.", 32)]
        public static int RELIC_RAID_DEFENDERS;

        [ServerProperty("autonomous_rvr", "relic_raid_third_realm", "Relic raid: level-50 bots of the third realm that join the fight. 0 keeps the third realm out.", 0)]
        public static int RELIC_RAID_THIRD_REALM;

        [ServerProperty("autonomous_rvr", "raid_muster_minutes", "Opening muster of a raid, in minutes: every assigned group must be there.", 20)]
        public static int RAID_MUSTER_MINUTES;

        [ServerProperty("autonomous_rvr", "raid_muster_extensions", "Extensions of the opening muster in minutes, comma separated, used one after the other while groups are still missing.", "10,10,5")]
        public static string RAID_MUSTER_EXTENSIONS;

        // Owner 2026-12-08: "al regroup i presenti attorno al portatore devono partire con il portatore dopo al massimo 3 minuti".
        // A new key, so the old relic_raid_regroup_minutes row (10) kept in the database does not override the new rule.
        [ServerProperty("autonomous_rvr", "relic_raid_regroup_limit_minutes", "Relic raid: longest regroup around the carrier after the pickup, in minutes (it ends early when every group is around the carrier).", 3)]
        public static int RELIC_RAID_REGROUP_MINUTES;

        [ServerProperty("autonomous_rvr", "relic_raid_home_muster_minutes", "Relic raid: muster at the home border keep after the crossing, in minutes (it ends early when every surviving group is there).", 20)]
        public static int RELIC_RAID_HOME_MUSTER_MINUTES;

        [ServerProperty("autonomous_rvr", "relic_raid_siege_minutes", "Relic raid: longest siege of the relic keep, in minutes.", 120)]
        public static int RELIC_RAID_SIEGE_MINUTES;

        [ServerProperty("autonomous_rvr", "raid_march_minutes", "Longest outbound march of a raid, in minutes. Marches with the relic carrier have no deadline.", 60)]
        public static int RAID_MARCH_MINUTES;

        [ServerProperty("autonomous_rvr", "raid_cooldown_success_minutes", "Wait before the next raid after a successful one, in minutes.", 30)]
        public static int RAID_COOLDOWN_SUCCESS_MINUTES;

        [ServerProperty("autonomous_rvr", "raid_cooldown_failure_minutes", "Wait before the next raid after a failed one, in minutes.", 10)]
        public static int RAID_COOLDOWN_FAILURE_MINUTES;

        /// <summary>The muster extensions in minutes; empty, negative or unreadable entries are skipped. Pure.</summary>
        public static int[] ParseMinutesList(string value) =>
            (value ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => int.TryParse(s, out int minutes) ? minutes : -1).Where(m => m > 0).ToArray();

        public static int[] MusterExtensions => ParseMinutesList(RAID_MUSTER_EXTENSIONS);
    }
}
