using System;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// The five classic battlegrounds and their level brackets (patch 1.60 values; the Battleground table
    /// wins where it has a row). Level is the only entry/exit limit (owner 2026-10-07); realm point earning
    /// stops at the battleground's total cap (owner 2026-12-01): RR3L0 up to Murdaigean, RR4L0 up to level 49
    /// (<see cref="BattlegroundRealmPointCap"/>).
    /// </summary>
    public static class BattlegroundBrackets
    {
        public sealed record Bracket(string Name, string CentralKeep, ushort RegionId, byte MinLevel, byte MaxLevel);

        private static readonly Bracket[] Period =
        {
            new("Abermenai", "Dun Abermenai", 253, 15, 19),
            new("Thidranki", "Thidranki Faste", 252, 20, 24),
            new("Murdaigean", "Dun Murdaigean", 251, 25, 29),
            new("Caledonia", "Caer Caledon", 250, 30, 35),
            new("Cathal Valley", "Dun Orseo", 165, 36, 49),
        };

        public static int Count => Period.Length;

        public static int LowestLevel => Period[0].MinLevel;
        public static int HighestLevel => Period[^1].MaxLevel;

        public static bool IsBattlegroundRegion(ushort regionId) =>
            regionId == 165 || (regionId is >= 250 and <= 253);

        private static Bracket[] _live;

        /// <summary>The live bracket for one of the four regions; the database row overrides the period default.</summary>
        public static Bracket Get(int index) => (_live ??= Load())[index];

        // Read once: the Battleground table is loaded at startup and never changes while running. Without a
        // running server (unit tests) the period values apply.
        private static Bracket[] Load()
        {
            var live = new Bracket[Period.Length];
            for (int index = 0; index < Period.Length; index++)
            {
                DbBattleground row = null;
                try { row = GameServer.Instance == null ? null : GameServer.KeepManager?.GetBattleground(Period[index].RegionId); }
                catch (Exception) { row = null; }
                live[index] = row == null ? Period[index] : Period[index] with { MinLevel = row.MinLevel, MaxLevel = row.MaxLevel };
            }
            return live;
        }

        public static Bracket ForRegion(ushort regionId)
        {
            for (int index = 0; index < Period.Length; index++)
                if (Period[index].RegionId == regionId) return Get(index);
            return null;
        }

        public static bool Allows(Bracket bracket, int level) =>
            bracket != null && level >= bracket.MinLevel && level <= bracket.MaxLevel;

        /// <summary>The single battleground a character of this level may enter, or null.</summary>
        public static Bracket ForLevel(int level)
        {
            for (int index = 0; index < Period.Length; index++)
            {
                Bracket bracket = Get(index);
                if (Allows(bracket, level)) return bracket;
            }
            return null;
        }

        public static bool LevelHasBracket(int level) => ForLevel(level) != null;

        public static bool CanEnter(GameLiving living, ushort regionId)
        {
            Bracket bracket = ForRegion(regionId);
            return bracket == null || living != null && Allows(bracket, living.Level);
        }

        /// <summary>Each realm's portal-keep arrival point. The four shared-layout battlegrounds use the
        /// same points; Cathal Valley has its own portal keeps and uses the points measured for it.</summary>
        public static GameLocation Entry(Bracket bracket, eRealm realm) =>
            bracket.RegionId == 165 ? CathalEntry(realm) : ClassicEntry(bracket, realm);

        private static GameLocation ClassicEntry(Bracket bracket, eRealm realm) => realm switch
        {
            eRealm.Albion => new GameLocation(bracket.Name + " Alb", bracket.RegionId, 38113, 53507, 4160, 3268),
            eRealm.Midgard => new GameLocation(bracket.Name + " Mid", bracket.RegionId, 53568, 23643, 4530, 3268),
            eRealm.Hibernia => new GameLocation(bracket.Name + " Hib", bracket.RegionId, 17367, 18248, 4320, 3268),
            _ => null,
        };

        /// <summary>
        /// Where a bot lands: open ground outside its portal keep's gate. The four shared-layout battlegrounds
        /// use the original field points; Cathal Valley uses the flat court just outside each portal-keep gate
        /// (200 units out for Albion, 800 for the other two, along the gate direction taken from the door
        /// positions), so the bot starts on the field mesh that reaches Dun Orseo. Run 19-20: the players'
        /// arrival point is up inside the portal keep, behind its keep door (players click through it); bots
        /// could not path out (NoPathFound), were sent home as stuck and teleported straight back, so no bot
        /// ever reached a battleground's central keep.
        /// </summary>
        public static GameLocation BotArrival(Bracket bracket, eRealm realm) =>
            bracket.RegionId == 165 ? CathalBotArrival(realm) : ClassicBotArrival(bracket, realm);

        private static GameLocation ClassicBotArrival(Bracket bracket, eRealm realm) => realm switch
        {
            eRealm.Albion => new GameLocation(bracket.Name + " Alb field", bracket.RegionId, 36428, 51260, 3952, 1883),
            eRealm.Midgard => new GameLocation(bracket.Name + " Mid field", bracket.RegionId, 53150, 26093, 4263, 668),
            eRealm.Hibernia => new GameLocation(bracket.Name + " Hib field", bracket.RegionId, 19714, 19085, 4094, 3699),
            _ => null,
        };

        /// <summary>Cathal Valley player arrival: the three portal-keep centres. Verify the floor in game.</summary>
        private static GameLocation CathalEntry(eRealm realm) => realm switch
        {
            eRealm.Albion => new GameLocation("Cathal Valley Alb", 165, 583575, 584548, 4896, 1988),
            eRealm.Midgard => new GameLocation("Cathal Valley Mid", 165, 574386, 538221, 4832, 571),
            eRealm.Hibernia => new GameLocation("Cathal Valley Hib", 165, 536186, 584836, 5800, 1791),
            _ => null,
        };

        /// <summary>Cathal Valley bot arrival: the flat court outside each portal-keep gate, along the gate
        /// direction. The Albion point is 200 units out: the old 800-unit point sat on a slope 27 units above
        /// the mesh. Verify the exact floor with the installed navmesh before release.</summary>
        private static GameLocation CathalBotArrival(eRealm realm) => realm switch
        {
            eRealm.Albion => new GameLocation("Cathal Valley Alb field", 165, 582990, 583930, 4899, 3607),
            eRealm.Midgard => new GameLocation("Cathal Valley Mid field", 165, 573473, 538953, 4832, 2624),
            eRealm.Hibernia => new GameLocation("Cathal Valley Hib field", 165, 535630, 583512, 5800, 766),
            _ => null,
        };

        /// <summary>
        /// The destination of Cathal Valley's clickable exit portal. The client has no ZONEJUMP for zone 165,
        /// so these are the same border-keep targets the classic battleground ZonePoint rows 1/2/11 use:
        /// Castle Sauvage (region 1), Svasud Faste (region 100) and Druim Ligen (region 200). Null for the
        /// four classic battlegrounds, which keep their client exits.
        /// </summary>
        public static GameLocation ExitDestination(Bracket bracket, eRealm realm) =>
            bracket?.RegionId == 165 ? CathalExitDestination(realm) : null;

        private static GameLocation CathalExitDestination(eRealm realm) => realm switch
        {
            eRealm.Albion => new GameLocation("Cathal Valley Alb exit", 1, 585039, 477305, 2600, 2990),
            eRealm.Midgard => new GameLocation("Cathal Valley Mid exit", 100, 766160, 669487, 5736, 0),
            eRealm.Hibernia => new GameLocation("Cathal Valley Hib exit", 200, 334435, 419941, 5184, 405),
            _ => null,
        };

        public static string Describe(Bracket bracket) =>
            $"{bracket.Name} (levels {bracket.MinLevel}-{bracket.MaxLevel})";
    }
}
