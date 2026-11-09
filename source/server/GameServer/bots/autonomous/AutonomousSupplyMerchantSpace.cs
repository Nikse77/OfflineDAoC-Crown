using System;
using System.Numerics;

namespace DOL.GS
{
    public static class AutonomousSupplyMerchantSpace
    {
        public const int ClearRadius = 100;

        /// <summary>
        /// Interaction spots are resolved only this close to the merchant; farther away the bot walks toward it.
        /// Issue #25 (2026-10-27): since a distant warband walks to its medallion merchant (7ef2d66), each bot
        /// 20,000-110,000 units out ran up to 18 multi-zone HasRoute probes every 15 seconds, all failing, and
        /// held NpcService ticks at 1-1.3 s. Up close the probes are single-zone corridor checks.
        /// </summary>
        public const int SpotSearchRange = 2_000;

        /// <summary>A failed search (all 18 candidates) waits this long before the next one.</summary>
        public const int RetryAfterFailureMs = 30_000;

        /// <summary>
        /// Owner 2026-11-08: a bot this close to its merchant that has not come closer for this long is put beside it
        /// (MoveTo) instead of failing the route three times and being relocated. Merchants sit on mesh islands (6 spots
        /// in the 2026-11-08 run: 21 terminal failures of "Collecting frontier medallion").
        /// </summary>
        public const int SnapAfterStalledMs = 10_000;

        /// <summary>Progress that restarts the stall clock.</summary>
        public const int ProgressUnits = 48;

        /// <summary>Whether the bot has stood still long enough, close enough, to be placed beside the merchant. Pure.</summary>
        public static bool ShouldSnap(float distanceToMerchant, long stalledMilliseconds, bool inCombat) =>
            !inCombat && ShouldResolveSpot(distanceToMerchant) && stalledMilliseconds >= SnapAfterStalledMs;

        /// <summary>A floor point beside the merchant, with no route requirement (the bot is placed there, not walked).</summary>
        public static bool TryResolveForSnap(IPathfindingMgr nav, Region region, Vector3 center, long botId,
            int interactionRadius, out Vector3 point)
        {
            point = default;
            Zone zone = region?.GetZone((int)center.X, (int)center.Y);
            if (zone == null || nav == null || !nav.IsAvailable || !nav.HasNavmesh(zone) || interactionRadius <= ClearRadius + 32) return false;
            // The spot must join the ground the merchant stands on: Svasud Faste has a patch of mesh beside Gwulla that joins nothing
            // (2026-11-08: a bot placed there stayed for 36 minutes).
            Vector3? merchantFloor = nav.GetClosestPoint(zone, center, 64, 64, 128, nav.DefaultFilters);
            for (int attempt = 0; attempt < 18; attempt++)
            {
                Vector3? floor = nav.GetClosestPoint(zone, center + Offset(botId, attempt, interactionRadius), 24, 24, 128, nav.DefaultFilters);
                if (!floor.HasValue || !IsInteractionSpot(center, floor.Value, interactionRadius - 8)) continue;
                if (merchantFloor.HasValue && !AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, floor.Value, merchantFloor.Value)) continue;
                point = floor.Value;
                return true;
            }
            return false;
        }

        /// <summary>Whether to look for an interaction spot now. Pure.</summary>
        public static bool ShouldResolveSpot(float distanceToMerchant) => distanceToMerchant <= SpotSearchRange;

        public static bool IsInteractionSpot(Vector3 center, Vector3 position, int interactionRadius)
        {
            return float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z) &&
                Vector2.DistanceSquared(new(center.X, center.Y), new(position.X, position.Y)) >= ClearRadius * ClearRadius &&
                Vector3.DistanceSquared(center, position) <= interactionRadius * interactionRadius;
        }

        public static Vector3 Offset(long id, int attempt, int interactionRadius)
        {
            float radius = Math.Min(interactionRadius - 32, 160 + attempt % 3 * 24);
            float angle = ((unchecked((ulong)id * 2654435761UL) % 360) + attempt * 137.50776f) * MathF.PI / 180;
            return new(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius, 0);
        }

        public static bool TryResolve(IPathfindingMgr nav, Region region, eRealm realm, Vector3 actor,
            Vector3 center, long botId, int interactionRadius, out Vector3 point)
        {
            point = default;
            Zone zone = region?.GetZone((int)center.X, (int)center.Y);
            if (zone == null || nav == null || !nav.IsAvailable || !nav.HasNavmesh(zone) || interactionRadius <= ClearRadius + 32) return false;
            for (int attempt = 0; attempt < 18; attempt++)
            {
                Vector3 desired = center + Offset(botId, attempt, interactionRadius);
                Vector3? floor = nav.GetClosestPoint(zone, desired, 24, 24, 128, nav.DefaultFilters);
                if (!floor.HasValue || !IsInteractionSpot(center, floor.Value, interactionRadius - 8) ||
                    !AutonomousRendezvousNavigation.HasLocalExit(nav, zone, floor.Value) ||
                    !AutonomousRvrRally.HasRoute(region, nav, realm, actor, floor.Value)) continue;
                point = floor.Value;
                return true;
            }
            return false;
        }
    }

    public sealed partial class AutonomousWorldBotController
    {
        private GameMerchant _supplySpaceMerchant;
        private Vector3 _supplySpaceCenter;
        private Vector3? _supplySpacePoint;
        private Zone _supplySpaceOriginZone;
        private long _nextSupplySpaceSearch;
        private float _supplyBestDistance = float.MaxValue;
        private long _supplyProgressTick;

        // Returns true only when a real transaction is in range and the bot
        // is clear of the NPC. Cached per visit; no population scan per AI turn.
        private bool ApproachSupplyMerchant(GameBot bot, GameMerchant merchant)
        {
            Vector3 center = new(merchant.X, merchant.Y, merchant.Z);
            int radius = ServerProperties.Properties.WORLD_PICKUP_DISTANCE;
            if (AutonomousSupplyMerchantSpace.IsInteractionSpot(center, new(bot.X, bot.Y, bot.Z), radius))
            {
                bot.StopMovingOnPath();
                bot.StopMoving();
                return true;
            }
            if (_supplySpaceMerchant != merchant || _supplySpaceCenter != center || _supplySpaceOriginZone != bot.CurrentZone)
            {
                _supplySpaceMerchant = merchant;
                _supplySpaceCenter = center;
                _supplySpaceOriginZone = bot.CurrentZone;
                _supplySpacePoint = null;
                _nextSupplySpaceSearch = 0;
            }
            int distance = bot.GetDistanceTo(merchant);
            long now = GameLoop.GameLoopTime;
            if (distance < _supplyBestDistance - AutonomousSupplyMerchantSpace.ProgressUnits || now - _supplyProgressTick > 60_000)
            {
                _supplyBestDistance = distance;
                _supplyProgressTick = now;
            }
            if (AutonomousSupplyMerchantSpace.ShouldSnap(distance, now - _supplyProgressTick, bot.InCombat) &&
                TrySnapBesideSupplyMerchant(bot, merchant, center, radius, distance)) return true;
            if (!_supplySpacePoint.HasValue && AutonomousSupplyMerchantSpace.ShouldResolveSpot(distance) &&
                GameLoop.GameLoopTime >= _nextSupplySpaceSearch)
            {
                string previousScope = NavQueryProfile.Enter("SupplySpot"); // diagnostics only (2026-11-09)
                bool resolved;
                Vector3 point;
                try
                {
                    resolved = AutonomousSupplyMerchantSpace.TryResolve(PathfindingProvider.Instance, bot.CurrentRegion, bot.Realm,
                        new(bot.X, bot.Y, bot.Z), center, bot.DatabaseID, radius, out point);
                }
                finally { NavQueryProfile.Leave(previousScope); }
                if (resolved) _supplySpacePoint = point;
                else
                    _nextSupplySpaceSearch = GameLoop.GameLoopTime + AutonomousSupplyMerchantSpace.RetryAfterFailureMs;
            }
            if (_supplySpacePoint.HasValue)
                IssuePath(bot, _supplySpacePoint.Value, preciseArrival: true);
            else if (!AutonomousSupplyMerchantSpace.ShouldResolveSpot(distance))
                IssuePath(bot, center); // no interaction spot resolved from far away yet: head toward the merchant, never stand still
            else
            {
                bot.StopMovingOnPath();
                bot.StopMoving();
            }
            return false;
        }

        /// <summary>
        /// Owner 2026-11-09: a service (Dyemaster and the like) that a bot close to it cannot walk up to is reached by placing the bot
        /// beside it (MoveTo), as for the supply merchants - but only on a spot that joins both the service's ground and the bot's
        /// own: a service that stands on a patch of mesh of its own (Camelot's Dyemaster Kael, 300 units above the street) gets
        /// no spot, so it is skipped as before and no bot is left on an island.
        /// </summary>
        private bool TrySnapBesideService(GameBot bot, GameNPC npc, Vector3 center, int radius)
        {
            int distance = bot.GetDistanceTo(npc);
            var nav = PathfindingProvider.Instance;
            if (!AutonomousSupplyMerchantSpace.ShouldResolveSpot(distance) ||
                !AutonomousSupplyMerchantSpace.TryResolveForSnap(nav, bot.CurrentRegion, center, bot.DatabaseID, radius, out Vector3 point) ||
                !AutonomousRvrRally.HasRoute(bot.CurrentRegion, nav, bot.Realm, new(bot.X, bot.Y, bot.Z), point))
                return false;
            int oldX = bot.X, oldY = bot.Y, oldZ = bot.Z;
            bot.StopMovingOnPath();
            bot.StopMoving();
            if (!bot.MoveTo(bot.CurrentRegionID, (int)Math.Round(point.X), (int)Math.Round(point.Y), (int)Math.Round(point.Z), bot.Heading))
                return false;
            bot.TryConsumeAutonomousPathFailure(out _, out _);
            bot.ForcePathReplot();
            ResetRouteOrderState();
            AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Recovery);
            bot.MarkAutonomousStateDirty();
            AutonomousBotStatusPersistence.Queue(bot);
            Log.Info($"AUTONOMOUS_SERVICE_SNAP bot=\"{bot.Name}\" id={bot.DatabaseID} service=\"{npc.Name}\" " +
                     $"region={bot.CurrentRegionID} from={oldX},{oldY},{oldZ} to={bot.X},{bot.Y},{bot.Z} distance={distance}");
            return true;
        }

        private bool TrySnapBesideSupplyMerchant(GameBot bot, GameMerchant merchant, Vector3 center, int radius, int distance)
        {
            _supplyProgressTick = GameLoop.GameLoopTime; // one attempt per stall period, whatever the outcome
            if (!AutonomousSupplyMerchantSpace.TryResolveForSnap(PathfindingProvider.Instance, bot.CurrentRegion, center,
                    bot.DatabaseID, radius, out Vector3 point)) return false;
            int oldX = bot.X, oldY = bot.Y, oldZ = bot.Z;
            bot.StopMovingOnPath();
            bot.StopMoving();
            if (!bot.MoveTo(bot.CurrentRegionID, (int)Math.Round(point.X), (int)Math.Round(point.Y), (int)Math.Round(point.Z), bot.Heading))
                return false;
            bot.TryConsumeAutonomousPathFailure(out _, out _);
            bot.ForcePathReplot();
            ResetRouteOrderState();
            _supplyBestDistance = float.MaxValue;
            AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Recovery);
            bot.MarkAutonomousStateDirty();
            AutonomousBotStatusPersistence.Queue(bot);
            Log.Info($"AUTONOMOUS_SUPPLY_MERCHANT_SNAP bot=\"{bot.Name}\" id={bot.DatabaseID} merchant=\"{merchant.Name}\" " +
                     $"region={bot.CurrentRegionID} from={oldX},{oldY},{oldZ} to={bot.X},{bot.Y},{bot.Z} distance={distance} activity=\"{bot.PersistentRecord?.CurrentGoal}\"");
            return true;
        }
    }
}
