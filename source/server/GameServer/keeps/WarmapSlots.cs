using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.Keeps
{
    /// <summary>
    /// The war map slot of a keep, and which keeps may be drawn on it. The client's war map has three realm pages
    /// (Albion 0, Midgard 1, Hibernia 2) of seven keep slots (0-6); a slot byte is page &lt;&lt; 6 | slot &lt;&lt; 3 | tower. The old
    /// frontiers keep the new frontiers' ID layout (50-56, 75-81, 100-106) but also hold relic keeps (57, 58, 82, 110, 111, 198)
    /// whose computed slot falls outside their page and overwrites another keep's icon, so while the new frontiers are not
    /// loaded only keeps with a valid slot are sent. Relic ownership travels in the packet's six relic bytes.
    /// </summary>
    public static class WarmapSlots
    {
        public const int NewFrontiersRegion = 163;
        public const int KeepSlotsPerPage = 7;

        /// <summary>Whether the war map is limited to keeps with a valid slot and the teleport is off.</summary>
        public static bool IsFilterActive() =>
            ServerProperties.Properties.WARMAP_MAP_OF_TO_NF && GameServer.KeepManager.GetKeepsOfRegion(NewFrontiersRegion).Count == 0;

        /// <summary>The page (0 Albion, 1 Midgard, 2 Hibernia), slot (0-6) and tower index of a keep ID, or false when it has none.</summary>
        public static bool TryGetSlot(int keepId, out int page, out int slot, out int tower)
        {
            int id = keepId & 0xFF;
            tower = keepId >> 8;
            int map = id / 25 - 1;
            page = map - 1;
            slot = id - (map * 25 + 25);
            return id <= 150 && page is >= 0 and <= 2 && slot is >= 0 and < KeepSlotsPerPage && tower is >= 0 and <= 7;
        }

        public static byte SlotByte(int page, int slot, int tower) => (byte)((page << 6) | (slot << 3) | tower);

        /// <summary>The keeps that may be sent when the filter is active: those with a valid slot.</summary>
        public static List<IGameKeep> Sendable(IEnumerable<IGameKeep> keeps) =>
            keeps.Where(keep => TryGetSlot(keep.KeepID, out _, out _, out _)).ToList();
    }
}
