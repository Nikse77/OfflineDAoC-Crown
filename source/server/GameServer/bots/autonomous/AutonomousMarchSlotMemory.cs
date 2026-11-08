using System.Collections.Concurrent;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-08: the army's column slots (beside the march leader) sometimes land on a patch of mesh nobody can reach
/// (Jamtland/Odin's Gate, 652094,609382). A member ordered there found no route, stood still, counted three terminal failures
/// and was put back at Svasud Faste, again and again: 0 of 128 Midgard bots came within 3,000 units of Bledmeer Faste in an hour.
/// The first member that fails to reach a slot marks it; for a few minutes the others walk to the keep instead, whose route
/// from the same spot is complete (227 + 114 nodes).
/// </summary>
public static class AutonomousMarchSlotMemory
{
    public const long RememberMilliseconds = 180_000;
    private const int CellShift = 10;

    private static readonly ConcurrentDictionary<(ushort Region, int X, int Y), long> Unreachable = new();

    public static (ushort Region, int X, int Y) Cell(ushort region, float x, float y) => (region, (int)x >> CellShift, (int)y >> CellShift);

    public static void MarkUnreachable(ushort region, float x, float y, long now)
    {
        if (Unreachable.Count > 2_000) Unreachable.Clear();
        Unreachable[Cell(region, x, y)] = now + RememberMilliseconds;
    }

    /// <summary>True while the slot's cell (about 1,000 units) or a neighbour was marked and the memory has not run out.</summary>
    public static bool IsUnreachable(ushort region, float x, float y, long now)
    {
        var (r, cx, cy) = Cell(region, x, y);
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                if (Unreachable.TryGetValue((r, cx + dx, cy + dy), out long until) && now < until)
                    return true;
        return false;
    }

    public static void ClearForTests() => Unreachable.Clear();
}
