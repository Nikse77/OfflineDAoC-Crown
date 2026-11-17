using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS
{
    public sealed partial class AutonomousWorldBotController
    {
        private static string Place(CampDestination camp) =>
            $"{camp.MonsterName} in {camp.ZoneName} ({camp.Id}) at region {camp.RegionId}, {camp.X} {camp.Y} {camp.Z}  |  " +
            $"dungeon {camp.IsDungeon}  |  frontier {camp.IsFrontier}";

        /// <summary>Owner 2026-11-17 (/checkbot): where the controller is sending the bot and why, read only.</summary>
        internal IEnumerable<string> DescribeForCheck()
        {
            long now = GameLoop.GameLoopTime;
            if (_camp != null)
                yield return $"Camp:  {Place(_camp)}  |  for {(_campStartedTick > 0 ? (now - _campStartedTick) / 1000 : 0)} s";
            if (_restingCamp != null)
                yield return $"Resting camp:  {Place(_restingCamp)}";
            if (_rvrDestination != null)
                yield return $"RvR destination:  {Place(_rvrDestination)}  |  shared event {_rvrSharedEvent}";
            if (_patrolDestination is Vector3 patrol)
                yield return $"Patrol point:  {patrol.X:0} {patrol.Y:0} {patrol.Z:0}";
            if (_serviceKind != null)
                yield return $"Service wanted:  {_serviceKind}  |  at {_serviceNpc?.Name ?? "no NPC chosen yet"}";
            if (_capitalTransitPhase != null)
                yield return $"Capital transit:  {_capitalTransitPhase}  |  group {_capitalTransitGroup}";
            if (_pendingStableChoice != null)
                yield return "A stable-master route is chosen and waiting to be used";
        }
    }
}
