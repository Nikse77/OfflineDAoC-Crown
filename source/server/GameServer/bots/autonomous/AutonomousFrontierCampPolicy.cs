using System;
using System.Linq;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-22: PvE groups may hunt in their realm's frontier, but one that was wiped out there chooses its next camps
    /// outside it. In the logs of 2026-12-21 and 22 enemy bots killed 253 of the 260 PvE groups wiped at a frontier camp, and such
    /// a group could draw another camp of the same frontier straight away.
    /// </summary>
    public static class AutonomousFrontierCampPolicy
    {
        /// <summary>A camp on the frontier maps. The shared frontier dungeons (Darkness Falls too) count as frontier but are not meant here.</summary>
        public static bool IsOutdoorFrontierCamp(bool isFrontier, bool isDungeon) => isFrontier && !isDungeon;

        /// <summary>The camps outside the frontier; all of them when none lies outside, so the group is never left without a goal.</summary>
        public static T[] OutsideFrontierFirst<T>(T[] camps, Func<T, bool> isOutdoorFrontier)
        {
            T[] outside = camps.Where(camp => !isOutdoorFrontier(camp)).ToArray();
            return outside.Length > 0 ? outside : camps;
        }
    }
}
