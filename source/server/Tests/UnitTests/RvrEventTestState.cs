using System.Reflection;

namespace DOL.GS.Tests;

internal static class RvrEventTestState
{
    // Production callers supply partial candidate lists. Tests must explicitly
    // isolate process-wide event state, not rely on missing rows cancelling
    // every event created by the previous fixture.
    internal static void Clear()
    {
        // These fixtures document the continuous (unstaged) assault; UT_StagedSiegeOct6 covers staging.
        AutonomousRvrEventLayer.StagedAssault = false;
        AutonomousRvrEventLayer.SiegeScheduling = false;
        // The draws are random in the game; the fixtures use the shortest patrol and conquest gap so their timelines are fixed.
        AutonomousRvrPatrolLock.Roll = () => 0d;
        AutonomousRvrCampaign.Roll = () => 0d;
        foreach (string name in new[] { "Events", "CarrierEvents", "CarrierTargets", "Cooldowns", "ReleasedForces", "Avoided", "SelectedKeeps", "SelectedRelics", "DefenseAlarms", "DefenseWarnings", "KeepCombatPressure", "PatrolHeld", "OpenedTicks" })
        {
            object value = typeof(AutonomousRvrEventLayer).GetField(name, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            value.GetType().GetMethod("Clear").Invoke(value, null);
        }
        // The pause after an assault is process-wide too, and any assault ending now starts it.
        foreach (string name in new[] { "LastConquest", "Gap", "LastConquestRegion" })
        {
            object value = typeof(AutonomousRvrCampaign).GetField(name, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            value.GetType().GetMethod("Clear").Invoke(value, null);
        }
        typeof(AutonomousRvrEventLayer).GetField("_nextStragglerSweep", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, 0L);
        typeof(AutonomousRvrEventLayer).GetField("_nextDefensePulse", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, 0L);
    }
}
