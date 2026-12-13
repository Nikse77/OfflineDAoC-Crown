using System;
using System.Linq;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-07 (relic raid plan): sizes and times of the raids run by the raid core. The dashboard Options tab
    /// sets them with the server stopped; every value is read at startup.
    /// </summary>
    public static class RaidProperties
    {
        [ServerProperty("autonomous_rvr", "relic_raid_attackers", "Relic raid: level-50 bots of the attacking realm (groups of eight, the High King's group included). The raid starts only with all of them.", 80)]
        public static int RELIC_RAID_ATTACKERS;

        // Owner 2026-12-11 (dragon raid plan, D3): the dragon raid's army, as the relic raid's.
        [ServerProperty("autonomous_rvr", "dragon_raid_attackers", "Dragon raid: level-50 bots of the realm (groups of eight, the High King's group included). The raid starts only with all of them.", 80)]
        public static int DRAGON_RAID_ATTACKERS;

        [ServerProperty("autonomous_rvr", "relic_raid_defenders", "Relic raid: level-50 bots of the relic's realm called to defend when the raid is seen.", 32)]
        public static int RELIC_RAID_DEFENDERS;

        [ServerProperty("autonomous_rvr", "relic_raid_third_realm", "Relic raid: level-50 bots of the third realm that join the fight. 0 keeps the third realm out.", 0)]
        public static int RELIC_RAID_THIRD_REALM;

        [ServerProperty("autonomous_rvr", "raid_muster_minutes", "Opening muster of a raid, in minutes: every assigned group must be there.", 20)]
        public static int RAID_MUSTER_MINUTES;

        [ServerProperty("autonomous_rvr", "raid_muster_extensions", "Extensions of the opening muster in minutes, comma separated, used one after the other while groups are still missing.", "10,10,5")]
        public static string RAID_MUSTER_EXTENSIONS;

        [ServerProperty("autonomous_rvr", "raid_muster_missing_groups", "Opening muster of a raid: how many assigned groups may be missing when it marches (0 to 10). The missing groups leave the raid; 0 keeps the old rule that every group must be there.", 2)]
        public static int RAID_MUSTER_MISSING_GROUPS;

        // Owner 2026-12-09: "dopo la presa della reliquia il portatore aspetta al massimo 2 minuti i gruppi del raid entro 4.000 unità,
        // poi riparte con quelli presenti; se arrivano tutti prima, parte prima". The database row is set to 2.
        [ServerProperty("autonomous_rvr", "relic_raid_regroup_minutes", "Relic raid: longest regroup around the carrier after the pickup, in minutes (it ends early when every group is around the carrier).", 2)]
        public static int RELIC_RAID_REGROUP_MINUTES;

        [ServerProperty("autonomous_rvr", "relic_raid_home_muster_minutes", "Relic raid: muster at the home border keep after the crossing, in minutes (it ends early when every surviving group is there).", 20)]
        public static int RELIC_RAID_HOME_MUSTER_MINUTES;

        [ServerProperty("autonomous_rvr", "relic_raid_siege_minutes", "Relic raid: longest siege of the relic keep, in minutes.", 120)]
        public static int RELIC_RAID_SIEGE_MINUTES;

        [ServerProperty("autonomous_rvr", "raid_march_minutes", "Longest outbound march of a raid, in minutes. Marches with the relic carrier have no deadline.", 60)]
        public static int RAID_MARCH_MINUTES;

        // Owner 2026-12-12: the speed song a march leader receives from a Minstrel, Bard or Skald is reduced while it leads.
        [ServerProperty("autonomous_rvr", "raid_march_leader_speed_song_reduction",
            "Raid march: percentage removed from the speed song a march leader receives from a Minstrel, Bard or Skald (0 to 100; the leader never falls below base speed).", 15)]
        public static int RAID_MARCH_LEADER_SPEED_SONG_REDUCTION;

        // Owner 2026-12-13: the dragon raid stops at the marker before the lair and renews buffs before entering.
        [ServerProperty("autonomous_rvr", "raid_front_buff_seconds",
            "Raid front: seconds the army holds at the marker before the lair before it enters and engages the boss. 0 disables the pause.", 120)]
        public static int RAID_FRONT_BUFF_SECONDS;

        // Owner 2026-12-13: the army also pauses at the last marker inside the lair before the first engage.
        [ServerProperty("autonomous_rvr", "raid_inner_buff_seconds",
            "Raid inner marker: seconds the army holds at the last marker inside the lair before the first engage. 0 disables the pause.", 30)]
        public static int RAID_INNER_BUFF_SECONDS;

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
