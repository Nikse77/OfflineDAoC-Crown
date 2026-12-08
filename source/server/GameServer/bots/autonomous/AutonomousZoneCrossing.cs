using System.Numerics;
using System.Runtime.CompilerServices;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-08 ("trova una soluzione generica per i passaggi tra due zone"): paths are planned inside one zone's navmesh,
    /// and the movement service used to pause an autonomous bot told to walk to a point in another zone (Pathfinder.ShouldPath,
    /// NpcMovementComponent.PathToInternal). Only some behaviours planned the border themselves (IssuePath, the march road, the
    /// rally), so formation followers, chasers and engine crews stood at the border until their next AI turn: of 2,052 formation
    /// checks with the place over a border in five minutes on 2026-12-08, 857 walked over it. Now the movement service itself
    /// crosses: it takes the next verified crossing toward the destination's zone (AutonomousZoneItinerary.TryNextStep, seams.json),
    /// walks to its inside point, steps straight over the border to its outside point and goes on in the new zone. A found crossing
    /// is kept for the bot while it heads for the same zone and about the same place, so a moving target does not replan every step.
    /// </summary>
    public static class AutonomousZoneCrossing
    {
        private static readonly Logger Log = LoggerManager.Create(typeof(AutonomousZoneCrossing));

        /// <summary>Within this of the inside point the bot steps over the border (the same reach IssuePath uses).</summary>
        public const float StepReach = 96f;
        /// <summary>A kept crossing serves a destination that moved up to this far.</summary>
        public const float GoalReuseDistance = 1_500f;
        public const long KeepMilliseconds = 60_000;
        /// <summary>After a search that found no crossing the bot waits this long before searching again.</summary>
        public const long RetryMilliseconds = 5_000;
        /// <summary>Crossings that keep sending the bot back over the same border are dropped after this many reversals.</summary>
        public const int MaximumReversals = 3;
        public const long NoneLogMilliseconds = 60_000;
        /// <summary>The step over the border is kept this long while the bot is still on the near side: the walk from the inside
        /// point to the outside one passes more than <see cref="StepReach"/> from the inside point before the border.</summary>
        public const long StepOverMilliseconds = 5_000;
        /// <summary>A border search split over several turns resumes after this pause (as IssuePath does).</summary>
        public const long DeferredRetryMilliseconds = 250;

        public enum Move
        {
            /// <summary>No crossing: the bot waits as before (the AI turn's own planning or recovery takes over).</summary>
            None,
            /// <summary>The border search runs over several turns; stand this turn without reporting a failure.</summary>
            Deferred,
            /// <summary>Walk (with a path) to the crossing's inside point.</summary>
            ToInside,
            /// <summary>Step straight over the border to the crossing's outside point.</summary>
            StepOver,
        }

        private sealed class State
        {
            public ushort Region, From, To;
            public Vector3 Goal;
            public AutonomousZoneBoundaryRouting.Step Step;
            public long Until, RetryAt, NextNoneLog, SteppingUntil, NextSearch;
            public AutonomousZoneBoundaryRouting.Step? LastTaken;
            public int Reversals;
        }

        private static readonly ConditionalWeakTable<GameBot, State> States = new();

        /// <summary>A kept crossing still serves this move: same region and zones, the goal near, not expired. Pure.</summary>
        public static bool Reuses(bool hasStep, ushort region, ushort from, ushort to, Vector3 goal, long now,
            ushort keptRegion, ushort keptFrom, ushort keptTo, Vector3 keptGoal, long until) =>
            hasStep && region == keptRegion && from == keptFrom && to == keptTo && now < until &&
            Vector2.Distance(new(goal.X, goal.Y), new(keptGoal.X, keptGoal.Y)) <= GoalReuseDistance;

        /// <summary>At the inside point the bot steps over; before it, it walks there. Pure.</summary>
        public static Move Leg(Vector3 position, AutonomousZoneBoundaryRouting.Step step) =>
            Vector3.DistanceSquared(position, step.Inside) <= StepReach * StepReach ? Move.StepOver : Move.ToInside;

        /// <summary>
        /// For NpcMovementComponent.PathToInternal: how an autonomous bot at <paramref name="position"/> heads for
        /// <paramref name="destination"/> in another zone of its region, and the point of that leg.
        /// </summary>
        public static Move Next(GameBot bot, Vector3 position, Vector3 destination, out Vector3 point)
        {
            point = destination;
            Region region = bot?.CurrentRegion;
            Zone from = bot?.CurrentZone;
            Zone to = region?.GetZone((int)destination.X, (int)destination.Y);
            if (region == null || from == null || to == null || from == to || !from.IsPathfindingEnabled || !to.IsPathfindingEnabled)
                return Move.None;
            IPathfindingMgr nav = PathfindingProvider.Instance;
            if (!nav.IsAvailable || !nav.HasNavmesh(from) || !nav.HasNavmesh(to)) return Move.None;
            State state = States.GetOrCreateValue(bot);
            long now = GameLoop.GameLoopTime;
            // Already stepping over this border: finish the step.
            if (now < state.SteppingUntil && state.Region == region.ID && state.From == from.ID && state.To == to.ID)
            {
                point = state.Step.Outside;
                return Move.StepOver;
            }
            bool kept = Reuses(state.Until > 0, region.ID, from.ID, to.ID, destination, now,
                state.Region, state.From, state.To, state.Goal, state.Until);
            if (!kept)
            {
                if (now < state.RetryAt && state.Region == region.ID && state.From == from.ID && state.To == to.ID)
                    return Move.None;
                if (now < state.NextSearch) return Move.Deferred;
                var budget = new AutonomousZoneItinerary.ZoneStepBudget();
                if (!AutonomousZoneItinerary.TryNextStep(region, from, to, position, destination, nav, out var step,
                        zone => AutonomousRealmBoundary.Allows(bot.Realm, region.ID, zone.ID), budget: budget))
                {
                    if (budget.Deferred)
                    {
                        state.NextSearch = now + DeferredRetryMilliseconds;
                        return Move.Deferred;
                    }
                    NoCrossing(bot, state, region, from, to, position, destination, now, "no verified crossing");
                    return Move.None;
                }
                // Each zone sending the bot back over the same border: it stands on ground that joins neither zone's main ground.
                if (state.LastTaken is { } last && AutonomousZoneBoundaryRouting.IsReversal(last, step))
                {
                    if (++state.Reversals >= MaximumReversals)
                    {
                        state.Reversals = 0;
                        state.LastTaken = null;
                        NoCrossing(bot, state, region, from, to, position, destination, now, "the crossings turn back on each other");
                        return Move.None;
                    }
                }
                else state.Reversals = 0;
                state.Region = region.ID;
                state.From = from.ID;
                state.To = to.ID;
                state.Goal = destination;
                state.Step = step;
                state.Until = now + KeepMilliseconds;
            }
            Move move = Leg(position, state.Step);
            if (move == Move.StepOver)
            {
                point = state.Step.Outside;
                state.LastTaken = state.Step;
                state.SteppingUntil = now + StepOverMilliseconds;
                state.Until = 0; // over the border the next move is planned from the new zone
            }
            else point = state.Step.Inside;
            return move;
        }

        private static void NoCrossing(GameBot bot, State state, Region region, Zone from, Zone to, Vector3 position, Vector3 destination,
            long now, string why)
        {
            state.Region = region.ID;
            state.From = from.ID;
            state.To = to.ID;
            state.Until = 0;
            state.RetryAt = now + RetryMilliseconds;
            if (now < state.NextNoneLog) return;
            state.NextNoneLog = now + NoneLogMilliseconds;
            if (Log.IsInfoEnabled) Log.Info($"AUTONOMOUS_ZONE_CROSSING_NONE bot={bot.Name} id={bot.ObjectID} region={region.ID} zone={from.ID}->{to.ID} " +
                     $"position={position.X:0},{position.Y:0},{position.Z:0} destination={destination.X:0},{destination.Y:0},{destination.Z:0} " +
                     $"why=\"{why}\" activity=\"{bot.PersistentRecord?.Activity}\"");
        }
    }
}
