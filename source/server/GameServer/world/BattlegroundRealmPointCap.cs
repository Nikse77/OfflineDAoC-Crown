using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-01: the total realm point cap of a battleground, as a realm level: RR3L0
    /// in the battlegrounds up to level 29 (Murdaigean) and RR4L0 up to level 49. At or above
    /// the cap a character earns no realm points from kills, keeps, quests or any other source
    /// while it is in that battleground. The base per-kill reward is unchanged.
    /// The legacy <see cref="DbBattleground.MaxRealmLevel"/> column is not used: the cap follows
    /// the battleground's level bracket (<see cref="DbBattleground.MaxLevel"/>).
    /// </summary>
    public static class BattlegroundRealmPointCap
    {
        /// <summary>RR3L0: the total cap of Abermenai, Thidranki and Murdaigean (up to level 29).</summary>
        public const int UpToMurdaigean = 20;

        /// <summary>RR4L0: the total cap of Caledonia and Cathal Valley (up to level 49).</summary>
        public const int UpToLevel49 = 30;

        /// <summary>The realm level at which the battleground stops paying realm points, or null when it has no cap.</summary>
        public static int? CapRealmLevel(DbBattleground battleground)
        {
            if (battleground == null)
                return null;
            if (battleground.MaxLevel <= 29)
                return UpToMurdaigean;
            if (battleground.MaxLevel <= 49)
                return UpToLevel49;
            return null;
        }

        public static bool IsAtCap(DbBattleground battleground, int realmLevel) =>
            CapRealmLevel(battleground) is int cap && realmLevel >= cap;

        /// <summary>The same check for a character's current region; false without a battleground or a server.</summary>
        public static bool IsAtCap(ushort regionId, int realmLevel)
        {
            DbBattleground battleground = GameServer.Instance == null
                ? null
                : GameServer.KeepManager?.GetBattleground(regionId);
            return IsAtCap(battleground, realmLevel);
        }
    }
}
