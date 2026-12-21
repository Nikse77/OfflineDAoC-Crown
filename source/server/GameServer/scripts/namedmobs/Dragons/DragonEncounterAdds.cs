using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.AI.Brain;
using DOL.GS;

namespace DOL.GS
{
    /// <summary>Total summons, not concurrent living adds. Deaths never replenish the budget.</summary>
    public sealed class DragonAddBudget
    {
        public const int Maximum = 6;
        public const long MinimumSpacing = 20_000;
        public int Spawned { get; private set; }
        private long _next;
        public bool Due(long now, int healthPercent) => Spawned < Maximum && now >= _next && healthPercent <= 85 - Spawned * 15;
        public void Commit(long now) { Spawned++; _next = now + MinimumSpacing; }
        public void Reset() { Spawned = 0; _next = 0; }
    }

    /// <summary>One per dragon brain. No repeating timers and at most six owned NPCs.</summary>
    public sealed class DragonEncounterAdds
    {
        /// <summary>Owner 2026-12-14: three messengers in every wave; each messenger summons two adds.</summary>
        public const int MessengersPerWave = 3;
        public const int MessengerAddsPerMessenger = 2;

        /// <summary>
        /// Owner 2026-12-14: a messenger add joins the dragon's fight once its path has brought it back to the dragon, and
        /// again whenever it stands there with nothing to fight. On the way it only answers what attacks it. Pure.
        /// </summary>
        public static bool JoinsDragonFight(bool arrivedAtDragon, bool hasAggro, bool inCombat) =>
            arrivedAtDragon && !hasAggro && !inCombat;

        /// <summary>
        /// Owner 2026-12-21: when the dragon dies, every messenger and every add it summoned leaves the world, fighting
        /// or not, so no add reaches the army after the death. The list is shared with the messengers, so it is copied
        /// before the walk. Returns how many were removed.
        /// </summary>
        public static int RemoveMessengersAndAdds(List<GameNPC> dragonAdds)
        {
            if (dragonAdds == null) return 0;
            GameNPC[] snapshot = dragonAdds.ToArray();
            dragonAdds.Clear();
            int removed = 0;
            foreach (GameNPC npc in snapshot)
                if (npc != null && npc.ObjectState == GameObject.eObjectState.Active && npc.RemoveFromWorld())
                    removed++;
            return removed;
        }

        private readonly DragonAddBudget _budget = new();
        private readonly List<GameNPC> _adds = new(DragonAddBudget.Maximum);
        private long _nextAttempt;

        public void Reset()
        {
            foreach (var add in _adds)
                if (add.ObjectState == GameObject.eObjectState.Active) add.Delete();
            _adds.Clear();
            _budget.Reset();
            _nextAttempt = 0;
        }

        public void Tick(GameNPC dragon, IEnumerable<GameLiving> enemies, bool engaged, bool airborne)
        {
            if (!dragon.IsAlive || dragon.ObjectState != GameObject.eObjectState.Active)
            { Reset(); return; }
            // A momentary target change must not replenish the six-add budget.
            if (!engaged)
            {
                if (dragon.HealthPercent == 100 && !dragon.InCombatInLast(30_000)) Reset();
                return;
            }
            long now = GameLoop.GameLoopTime;
            if (airborne || now < _nextAttempt || !_budget.Due(now, dragon.HealthPercent)) return;
            _nextAttempt = now + 5_000; // Failed geometry/target checks are bounded, not retried every tick.
            var targets = enemies.Where(t => ValidTarget(dragon, t) && dragon.IsWithinRadius(t, 3000)).ToArray();
            if (targets.Length == 0) return;
            int first = Random.Shared.Next(targets.Length);
            for (int i = 0; i < Math.Min(12, targets.Length); i++)
            {
                GameLiving target = targets[(first + i) % targets.Length];
                var nav = PathfindingProvider.Instance;
                var zone = target.CurrentZone;
                if (!TryPosition(nav, zone, new(target.X, target.Y, target.Z), _budget.Spawned,
                    _adds.Where(a => a.IsAlive).Select(a => new Vector3(a.X,a.Y,a.Z)).ToArray(), out var position)) continue;
                GameNPC add = Create(dragon);
                add.CurrentRegion = dragon.CurrentRegion;
                add.X = (int)position.X; add.Y = (int)position.Y; add.Z = (int)position.Z;
                add.Heading = dragon.Heading;
                // No legacy ChoosePath package: this NPC is already on a connected combat floor.
                if (!add.AddToWorld()) { add.Delete(); continue; }
                _adds.Add(add);
                _budget.Commit(now);
                Engage(add, target);
                return; // Never emit a catch-up batch when several health phases were crossed.
            }
        }

        /// <summary>
        /// Owner 2026-12-13: give an add its aggro target at once, as the dragon's own summons already did. The
        /// messenger adds used to spawn with the messenger's path and no target, and stood at the lair centre.
        /// </summary>
        public static bool Engage(GameNPC add, GameLiving target)
        {
            // The caller already selected a valid target (the dragon's own filter, or its current target);
            // do not re-run the source-realm rule here, or a summon could refuse the very target it was made for.
            if (add?.Brain is not StandardMobBrain brain || target?.IsAlive != true ||
                target.ObjectState != GameObject.eObjectState.Active || add.CurrentRegionID != target.CurrentRegionID)
                return false;
            brain.AddToAggroList(target, 100);
            brain.NextThinkTick = GameLoop.GameLoopTime;
            return true;
        }

        /// <summary>The nearest player, bot or controlled pet an add may attack; null if none.</summary>
        public static GameLiving NearestTarget(GameNPC add, int radius)
        {
            if (add == null || radius <= 0)
                return null;
            ushort reach = (ushort)Math.Min(radius, ushort.MaxValue);
            IEnumerable<GameLiving> candidates = add.GetPlayersInRadius(reach).Cast<GameLiving>()
                .Concat(add.GetNPCsInRadius(reach).Cast<GameLiving>());
            return candidates.Where(target => ValidTarget(add, target))
                .OrderBy(target => add.GetDistanceTo(target))
                .FirstOrDefault();
        }

        /// <summary>The dragon's target when it is valid, else the nearest valid target (owner 2026-12-13).</summary>
        public static bool EngageOrNearest(GameNPC add, GameLiving preferred, int radius = 6000) =>
            Engage(add, preferred) || Engage(add, NearestTarget(add, radius));

        public static GameNPC Create(GameNPC dragon) => dragon switch
        {
            AlbGolestandt => new GolestandtSpawnedAdd(),
            MidGjalpinulva => new GjalpinulvaSpawnedAdd(),
            HibCuuldurach => new CuuldurachSpawnedAdd(),
            _ => throw new ArgumentException("Not a mainland dragon", nameof(dragon))
        };

        public static bool ValidTarget(GameNPC source, GameLiving target)
        {
            if (target?.IsAlive != true || target.ObjectState != GameObject.eObjectState.Active ||
                source.CurrentRegionID != target.CurrentRegionID) return false;
            bool participant = target is GamePlayer or GameBot || target is GameNPC { Brain: ControlledMobBrain pet } &&
                pet.GetLivingOwner() is GamePlayer or GameBot;
            if (!participant || target.IsStealthed || target.effectListComponent.ContainsEffectForEffectType(eEffect.Shade)) return false;
            if (target is GameBot { IsOnStableMasterRoute: true } || target is GamePlayer { Steed: not null }) return false;
            return GameServer.ServerRules.IsAllowedToAttack(source, target, true);
        }

        public static bool TryPosition(IPathfindingMgr nav, Zone zone, Vector3 target, int slot,
            IReadOnlyCollection<Vector3> occupied, out Vector3 position)
        {
            position = default;
            if (nav == null || zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone)) return false;
            var targetFloor = nav.GetClosestPoint(zone, target, 32, 32, 128, nav.DefaultFilters);
            if (!targetFloor.HasValue || Math.Abs(targetFloor.Value.Z-target.Z)>128) return false;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                double angle = (slot * 137.5 + attempt * 30) * Math.PI / 180;
                float radius = 240 + attempt % 3 * 100;
                Vector3 raw = targetFloor.Value + new Vector3((float)Math.Cos(angle)*radius,(float)Math.Sin(angle)*radius,0);
                var floor = nav.GetClosestPoint(zone,raw,32,32,192,nav.DefaultFilters);
                if (!floor.HasValue || occupied.Any(p=>Vector3.DistanceSquared(p,floor.Value)<160*160) ||
                    !nav.HasLineOfSight(zone,floor.Value,targetFloor.Value,nav.DefaultFilters) ||
                    !AutonomousZoneItinerary.HasCompleteCorridor(nav,zone,floor.Value,targetFloor.Value) ||
                    !AutonomousZoneItinerary.HasCompleteCorridor(nav,zone,targetFloor.Value,floor.Value)) continue;
                position = floor.Value;
                return true;
            }
            return false; // Never spawn into an unvalidated rock or an isolated pocket.
        }
    }
}

namespace DOL.AI.Brain
{
    /// <summary>Only the three dragons' approved adds; ordinary mob AI is unchanged.</summary>
    public class DragonEncounterAddBrain : StandardMobBrain
    {
        private static readonly DOL.Logging.Logger AddLog = DOL.Logging.LoggerManager.Create(typeof(DragonEncounterAddBrain));
        private bool _arrivalLogged;

        public override bool CanBaf { get => false; set { } }
        public override bool CanAggroTarget(GameLiving target) => DragonEncounterAdds.ValidTarget(Body, target);

        /// <summary>Owner 2026-12-14: the dragon a messenger add walks back to; null for the dragon's own summons.</summary>
        public GameNPC Dragon { get; set; }

        /// <summary>
        /// Owner 2026-12-14: the messenger adds used to reach the centre of the lair and stand there doing nothing. At the end
        /// of its path an add takes the dragon's target (else the nearest valid one), and does so again whenever it is idle.
        /// </summary>
        protected void JoinDragonFight(bool arrivedAtDragon)
        {
            if (Dragon == null || !DragonEncounterAdds.JoinsDragonFight(arrivedAtDragon, HasAggro, Body.InCombat))
                return;
            GameLiving target = Dragon.IsAlive ? Dragon.TargetObject as GameLiving : null;
            bool engaged = DragonEncounterAdds.EngageOrNearest(Body, target);
            if (_arrivalLogged)
                return;
            _arrivalLogged = true;
            if (AddLog.IsInfoEnabled)
                AddLog.Info($"DRAGON_MESSENGER_ADD_ARRIVED add=\"{Body.Name}\" dragon=\"{Dragon.Name}\" engaged={engaged} " +
                            $"target=\"{(target?.Name ?? "none")}\" at={Body.X},{Body.Y},{Body.Z}");
        }
    }
}
