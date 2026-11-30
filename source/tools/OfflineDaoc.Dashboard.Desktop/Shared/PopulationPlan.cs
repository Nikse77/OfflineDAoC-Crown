using System;
using System.Collections.Generic;

namespace OfflineDaoc.Launcher;

/// <summary>Pure decisions for the dashboard's level-1 creation loop.</summary>
internal static class PopulationPlan
{
    /// <summary>
    /// The 3% stealth bots are added on top of the requested normal batch, so they must not fill
    /// the 1–14 normal target. The class counts come from one realm and the 1–14 level band.
    /// </summary>
    internal static (int Normal, int Stealth) SplitBand(IEnumerable<(int ClassId, int Count)> classCounts)
    {
        int normal = 0, stealth = 0;
        foreach ((int classId, int count) in classCounts)
        {
            if (BotCharacterGenerator.IsStealthClass(classId)) stealth += count;
            else normal += count;
        }

        return (normal, stealth);
    }

    internal static int NextCreation(int current, int target, int batch, int total, int totalCap)
    {
        int deficit = Math.Max(0, target - current);
        if (deficit == 0 || batch <= 0) return 0;
        int room = totalCap > 0 ? Math.Max(0, totalCap - total) : int.MaxValue;
        return Math.Min(Math.Min(deficit, batch), room);
    }
}
