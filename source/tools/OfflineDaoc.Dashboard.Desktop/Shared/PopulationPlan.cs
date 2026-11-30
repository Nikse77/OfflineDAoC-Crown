using System;

namespace OfflineDaoc.Launcher;

/// <summary>Pure batch decision for the dashboard's level-1 creation loop.</summary>
internal static class PopulationPlan
{
    internal static int NextCreation(int current, int target, int batch, int total, int totalCap)
    {
        int deficit = Math.Max(0, target - current);
        if (deficit == 0 || batch <= 0) return 0;
        int room = totalCap > 0 ? Math.Max(0, totalCap - total) : int.MaxValue;
        return Math.Min(Math.Min(deficit, batch), room);
    }
}
