using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace DOL.GS
{
    /// <summary>
    /// Walking topology, not a new mover. Rectangular zones need not tile the
    /// whole region: a straight chord toward a distant goal can leave the map.
    /// Choose adjacent zones, then let the existing Detour path follow each leg.
    /// Shared seam samples are bounded and cached, never sampled each AI tick.
    /// Owner 2026-11-22: a crossing prefers the middle half of the shared border
    /// (the central two quarters); the outer quarters remain the fallback.
    /// Owner 2026-12-03: when the seam file lists the walkable gap, its middle half is used instead
    /// of the full shared rectangle, so a short gap's eastern end is not called central.
    /// </summary>
    public static class AutonomousZoneItinerary
    {
        /// <summary>
        /// The middle half of a gap between two ends, with the 96-unit corner guard: the two central
        /// quarters the owner asked for. Pure.
        /// </summary>
        public static (float Low, float High) CentralBand(float low, float high)
        {
            float guard = MathF.Max(96f, (high - low) * 0.25f);
            return (low + guard, high - guard);
        }

        public readonly record struct Edge(Zone From, Zone To, bool Vertical, float Border, float Low, float High, int Direction,
            float? CentralLowOverride = null, float? CentralHighOverride = null)
        {
            /// <summary>The middle half of the edge's gap, with the 96-unit corner guard.</summary>
            public float CentralLow => CentralLowOverride ?? CentralBand(Low, High).Low;
            public float CentralHigh => CentralHighOverride ?? CentralBand(Low, High).High;

            /// <summary>The same edge with the middle half taken from the walkable gap instead of the full border.</summary>
            public Edge WithCentralBand(float low, float high) => this with { CentralLowOverride = low, CentralHighOverride = high };

            public bool IsCentral(Vector3 point)
            {
                float along = Vertical ? point.Y : point.X;
                return along >= CentralLow && along <= CentralHigh;
            }

            public AutonomousZoneBoundaryRouting.Step At(float coordinate, float z) => At(coordinate, z, false);
            public AutonomousZoneBoundaryRouting.Step AtCentral(float coordinate, float z) => At(coordinate, z, true);

            public AutonomousZoneBoundaryRouting.Step AtBand(float coordinate, float z, float low, float high)
            {
                Debug.Assert(low <= high, "seam band is inverted");
                coordinate = Math.Clamp(coordinate, low, high);
                return Vertical
                    ? new(new(Border - Direction * 64, coordinate, z), new(Border + Direction * 64, coordinate, z))
                    : new(new(coordinate, Border - Direction * 64, z), new(coordinate, Border + Direction * 64, z));
            }

            private AutonomousZoneBoundaryRouting.Step At(float coordinate, float z, bool central)
            {
                float low = central ? CentralLow : Low + 96;
                float high = central ? CentralHigh : High - 96;
                return AtBand(coordinate, z, low, high);
            }
        }

        /// <summary>
        /// Owner 2026-12-05: a continuous walkable gap on one zone border: crossings with the same pair of
        /// walkable areas, split where the listed points are more than 128 units apart. The central band
        /// is computed on this gap, never on the union of separate gaps.
        /// </summary>
        public readonly record struct SeamGap(
            float Low,
            float High,
            float CentralLow,
            float CentralHigh,
            AutonomousZoneSeams.Crossing[] Crossings,
            int InsideArea,
            int OutsideArea)
        {
            public float Length => High - Low;
            public bool HasCentralBand => Length >= 256f;
            public float Centre => (Low + High) * 0.5f;

            public bool ContainsAlong(float along) => along >= Low && along <= High;

            public bool IsCentral(float along, float z)
            {
                if (!HasCentralBand || along < CentralLow || along > CentralHigh) return false;
                foreach (AutonomousZoneSeams.Crossing crossing in Crossings)
                    if (MathF.Abs(crossing.InsideZ - z) <= 160f) return true;
                return false;
            }

            public float CentreDistance(float along) => MathF.Abs(along - Centre);

            public static SeamGap Create(float low, float high, AutonomousZoneSeams.Crossing[] crossings,
                int insideArea, int outsideArea)
            {
                Debug.Assert(low <= high, "seam gap range is inverted");
                if (high - low < 256f)
                    return new(low, high, low, high, crossings, insideArea, outsideArea);
                (float centralLow, float centralHigh) = CentralBand(low, high);
                Debug.Assert(centralLow <= centralHigh, "seam gap central band is inverted");
                return new(low, high, centralLow, centralHigh, crossings, insideArea, outsideArea);
            }
        }

        /// <summary>
        /// Splits the listed crossings of one border into continuous walkable gaps: same pair of areas,
        /// ordered by <see cref="AutonomousZoneSeams.Crossing.Along"/>, a hole over 128 units (two file
        /// steps) starts a new gap. Pure; used by the topology cache and by the unit tests.
        /// </summary>
        public static SeamGap[] BuildSeamGaps(IReadOnlyList<AutonomousZoneSeams.Crossing> crossings)
        {
            if (crossings == null || crossings.Count == 0) return [];
            var gaps = new List<SeamGap>();
            foreach (var group in crossings.GroupBy(c => (c.InsideArea, c.OutsideArea)))
            {
                AutonomousZoneSeams.Crossing[] points = group.OrderBy(c => c.Along).ToArray();
                int start = 0;
                for (int i = 1; i <= points.Length; i++)
                {
                    if (i < points.Length && points[i].Along - points[i - 1].Along <= 128f) continue;
                    AutonomousZoneSeams.Crossing[] slice = points[start..i];
                    float low = slice[0].Along;
                    float high = slice[^1].Along;
                    gaps.Add(SeamGap.Create(low, high, slice, group.Key.InsideArea, group.Key.OutsideArea));
                    start = i;
                }
            }
            gaps.Sort((a, b) => a.Low.CompareTo(b.Low));
            return gaps.ToArray();
        }

        private sealed class Topology
        {
            public readonly Zone[] Zones;
            public readonly Dictionary<Zone, Edge[]> Edges;
            /// <summary>Only the borders the seam file lists (real ground meets there); null without seam data.</summary>
            public readonly Dictionary<Zone, Edge[]> SeamEdges;
            public readonly Dictionary<(Edge Edge, int Height), AutonomousZoneBoundaryRouting.Step[]> Samples = new();
            public readonly Dictionary<Edge, SeamStep[]> SeamSteps = new();
            public readonly Dictionary<Edge, SeamStep[][]> SeamAreas = new();
            public readonly Dictionary<Edge, SeamStep[][]> SeamPairAreas = new();
            public readonly Dictionary<Edge, SeamGap[]> SeamGapCache = new();
            /// <summary>Planned-chain look-ahead answers by border, chain, far-side point and mesh revision (bounded).</summary>
            public readonly Dictionary<(Edge Edge, string Chain, Vector3 Outside, long Revision), bool> LookAhead = new();
            public readonly ushort RegionId;
            public readonly bool Seams;
            public Topology(IReadOnlyList<Zone> zones, ushort regionId = 0)
            {
                Zones = zones.ToArray();
                RegionId = regionId != 0 ? regionId : Zones.FirstOrDefault()?.ZoneRegion?.ID ?? 0;
                Seams = RegionId != 0 && AutonomousZoneSeams.Covers(RegionId);
                Edges = Zones.ToDictionary(zone => zone, zone => Zones
                    .Where(other => TryGetSharedEdge(zone, other, out _))
                    .Select(other => { TryGetSharedEdge(zone, other, out Edge edge); return edge; }).ToArray());
                if (Seams)
                    SeamEdges = Edges.ToDictionary(pair => pair.Key, pair => pair.Value
                        .Where(edge => AutonomousZoneSeams.For(RegionId, edge.From.ID, edge.To.ID) != null).ToArray());
            }
        }

        private static readonly ConditionalWeakTable<Region, Topology> Topologies = new();

        /// <summary>
        /// Owner 2026-12-01: a zone-step search stops after this much corridor-candidate work and the
        /// caller keeps its route order for the next AI turn. The corridor proofs already made are
        /// cached, so the retry resumes cheaply instead of blocking one game tick for the whole border
        /// search. A null budget keeps the original unbounded behavior for probes and other callers.
        /// Kept small on purpose: a group can hit the same hard border together, and several
        /// such slices landing in one game tick would otherwise add up to a stall of their own.
        /// </summary>
        public sealed class ZoneStepBudget
        {
            public const int DefaultMilliseconds = 50;
            private readonly int _milliseconds;
            private readonly Func<long> _clock;
            private long _deadline;
            private bool _started;

            public ZoneStepBudget(int milliseconds = DefaultMilliseconds, Func<long> clock = null)
            {
                _milliseconds = Math.Max(1, milliseconds);
                _clock = clock ?? (() => Environment.TickCount64);
            }

            public bool Deferred { get; private set; }

            /// <summary>
            /// Starts the clock at the first corridor candidate, so map and route preparation (and a
            /// GC pause during it) can never use the slice up before the search has tried anything:
            /// every slice that reaches a candidate tests at least one before it can defer.
            /// </summary>
            public void StartClock()
            {
                if (_started) return;
                _started = true;
                _deadline = _clock() + _milliseconds;
            }

            /// <summary>True once the budget is spent; every later call stays true.</summary>
            public bool ShouldStop()
            {
                if (Deferred) return true;
                if (!_started) return false;
                if (_clock() < _deadline) return false;
                Deferred = true;
                return true;
            }
        }

        // A seam crossing that already worked for the same border, planned route, goal area and
        // mesh revision. Another bot only has to prove its own start -> Inside (and Outside -> goal
        // on the final border); the 20+ alternative corridor proofs are not repeated. Only a
        // crossing in the preferred middle half, on allowed ground, is remembered
        // (owner rules, 2026-11-21 and 2026-11-22).
        private readonly record struct SolvedBorderKey(ushort Region, ushort From, ushort To, uint RouteHash,
            int GoalArea, int GoalCellX, int GoalCellY, bool Final, long RouteRevisionHash);

        private readonly record struct SolvedBorder(AutonomousZoneBoundaryRouting.Step Step, bool Listed);

        private const int SolvedBorderCacheLimit = 4096;
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<SolvedBorderKey, SolvedBorder> SolvedBorders = new();

        public static bool TryGetSharedEdge(Zone from, Zone to, out Edge edge)
        {
            edge = default;
            if (from == null || to == null || from == to) return false;
            float low = Math.Max(from.YOffset, to.YOffset);
            float high = Math.Min(from.YOffset + from.Height, to.YOffset + to.Height);
            if (high - low >= 256)
            {
                if (from.XOffset + from.Width == to.XOffset)
                    edge = new(from, to, true, to.XOffset, low, high, 1);
                else if (to.XOffset + to.Width == from.XOffset)
                    edge = new(from, to, true, from.XOffset, low, high, -1);
            }
            if (edge.From != null) return true;
            low = Math.Max(from.XOffset, to.XOffset);
            high = Math.Min(from.XOffset + from.Width, to.XOffset + to.Width);
            if (high - low >= 256)
            {
                if (from.YOffset + from.Height == to.YOffset)
                    edge = new(from, to, false, to.YOffset, low, high, 1);
                else if (to.YOffset + to.Height == from.YOffset)
                    edge = new(from, to, false, from.YOffset, low, high, -1);
            }
            return edge.From != null;
        }

        public static Zone[] FindZoneRoute(IReadOnlyList<Zone> zones, Zone from, Zone to)
        {
            return FindZoneRoute(new Topology(zones), from, to, null);
        }

        private static Zone[] FindZoneRoute(Topology topology, Zone from, Zone to, HashSet<Edge> excluded, Func<Zone, bool> allowed = null,
            bool seamsOnly = false)
        {
            Dictionary<Zone, Edge[]> graph = seamsOnly && topology.SeamEdges != null ? topology.SeamEdges : topology.Edges;
            var previous = new Dictionary<Zone, Zone> { [from] = null };
            var queue = new Queue<Zone>();
            queue.Enqueue(from);
            while (queue.TryDequeue(out Zone current))
            {
                if (current == to)
                {
                    var result = new List<Zone>();
                    for (Zone cursor = to; cursor != null; cursor = previous[cursor]) result.Add(cursor);
                    result.Reverse();
                    return result.ToArray();
                }
                if (!graph.TryGetValue(current, out Edge[] edges)) continue;
                foreach (Edge edge in edges)
                {
                    if (excluded?.Contains(edge) == true || previous.ContainsKey(edge.To) || allowed?.Invoke(edge.To) == false) continue;
                    previous[edge.To] = current;
                    queue.Enqueue(edge.To);
                }
            }
            return Array.Empty<Zone>();
        }

        /// <summary>
        /// Shortest zone chain from the start's ground to the goal's ground over the seam file's
        /// (zone, area) graph; empty when either ground is unknown or they do not connect.
        /// </summary>
        /// <summary>How near a border crossing must be, and how close in height, to tell which ground the bot stands on.</summary>
        /// <summary>Tool (UT_CrossingAreaAudit): plan with the road anchor only, as before 2026-11-04.</summary>
        public static bool LegacyStartAreaForAudit;

        public const float CrossingRange = 256f;
        public const float CrossingHeightRange = 96f;

        /// <summary>Pure rule: the area of the crossing nearest the point, in range and at about the same height.</summary>
        public static int? NearestCrossingArea(IEnumerable<(Vector2 Position, float Z, int Area)> crossings, Vector3 point)
        {
            int? best = null;
            float bestDistance = CrossingRange * CrossingRange;
            foreach (var (position, z, area) in crossings)
            {
                if (area < 0 || Math.Abs(z - point.Z) > CrossingHeightRange) continue;
                float distance = Vector2.DistanceSquared(position, new(point.X, point.Y));
                if (distance > bestDistance) continue;
                bestDistance = distance;
                best = area;
            }
            return best;
        }

        private static int? AreaFromNearestCrossing(Topology topology, Zone from, Vector3 start)
        {
            if (!topology.Edges.TryGetValue(from, out Edge[] edges)) return null;
            IEnumerable<(Vector2, float, int)> Listed()
            {
                foreach (Edge edge in edges)
                {
                    AutonomousZoneSeams.Crossing[] crossings = AutonomousZoneSeams.For(topology.RegionId, from.ID, edge.To.ID);
                    if (crossings == null) continue;
                    foreach (var crossing in crossings)
                        yield return (edge.Vertical ? new Vector2(edge.Border, crossing.Along) : new Vector2(crossing.Along, edge.Border),
                            crossing.InsideZ, crossing.InsideArea);
                }
            }
            return NearestCrossingArea(Listed(), start);
        }

        private static Zone[] FindAreaRoute(Topology topology, Zone from, Zone to, Vector3 start, Vector3 goal, Func<Zone, bool> allowed)
        {
            if (!topology.Seams) return Array.Empty<Zone>();
            // Owner 2026-11-04: a bot standing at a border takes the ground the seam file lists for that spot. The nearest road
            // anchor can lie on another piece of ground a thousand units away: at Emain Macha's 211>212 border the bot on
            // Cruachan Gorge's main ground was taken for one on a ledge and sent east, and Breifine sent it back, for ever.
            int? startArea = (LegacyStartAreaForAudit ? null : AreaFromNearestCrossing(topology, from, start)) ?? AutonomousZoneRoads.AreaAt(from, start);
            int? goalArea = AutonomousZoneRoads.AreaAt(to, goal) ?? AutonomousZoneSeams.MainArea(topology.RegionId, to.ID);
            if (startArea == null || goalArea == null) return Array.Empty<Zone>();
            var graph = AutonomousZoneSeams.AreaGraph(topology.RegionId);
            var zones = topology.Zones.ToDictionary(zone => zone.ID);
            var origin = (from.ID, startArea.Value);
            var target = (to.ID, goalArea.Value);
            var previous = new Dictionary<(ushort, int), (ushort, int)> { [origin] = origin };
            var queue = new Queue<(ushort Zone, int Area)>();
            queue.Enqueue(origin);
            while (queue.TryDequeue(out var current))
            {
                if (current == target)
                {
                    var result = new List<Zone>();
                    for (var cursor = current; ; cursor = previous[cursor])
                    {
                        result.Add(zones[cursor.Item1]);
                        if (cursor == origin) break;
                    }
                    result.Reverse();
                    return result.ToArray();
                }
                if (!graph.TryGetValue(current, out var links)) continue;
                foreach (var next in links)
                {
                    if (previous.ContainsKey(next) || !zones.TryGetValue(next.Zone, out Zone zone) || allowed?.Invoke(zone) == false) continue;
                    previous[next] = current;
                    queue.Enqueue(next);
                }
            }
            return Array.Empty<Zone>();
        }

        public static bool TryNextStep(Region region, Zone from, Zone to, Vector3 start, Vector3 goal,
            IPathfindingMgr nav, out AutonomousZoneBoundaryRouting.Step step, Func<Zone, bool> allowed = null,
            [System.Runtime.CompilerServices.CallerMemberName] string caller = "",
            [System.Runtime.CompilerServices.CallerFilePath] string callerFile = "",
            ZoneStepBudget budget = null)
        {
            long profiled = NavQueryProfile.Start();
            string previousScope = NavQueryProfile.Enter("ZoneStep<-" + caller);
            _stepDepth++;
            try
            {
                // A failed step is a run of corridor proofs (1-3 s on long borders); the same start
                // spot, zone pair, goal area and allowed zones fail the same way for a while.
                step = default;
                if (region == null || from == null || to == null) return false;
                if (budget?.ShouldStop() == true) return false;
                int allowedMask = 0;
                if (allowed != null)
                    foreach (Zone zone in region.Zones) allowedMask = allowedMask * 31 + (allowed(zone) ? zone.ID : 0);
                var key = (region.ID, from.ID, to.ID, (int)start.X >> 9, (int)start.Y >> 9, (int)start.Z >> 8,
                    (int)goal.X >> 11, (int)goal.Y >> 11, allowedMask);
                long now = GameLoop.GameLoopTime;
                if (FailedSteps.TryGetValue(key, out long until) && now < until) return false;
                AutonomousZoneStepStore.EnsureLoaded(SolvedSteps);
                if (SolvedSteps.TryGetValue(key, out var solved))
                {
                    step = solved.Step;
                    SolvedSteps[key] = (solved.Step, now);
                    return true;
                }
                // Owner 2026-11-29: the exact-key cache above is too narrow for a group. Members a few
                // hundred units apart produced different start cells and each re-ran the same failed
                // border search. A failure cached by ground area and coarse cells is safe to reuse:
                // seam areas are connected ground, and the geometry revision invalidates it on a mesh
                // or door change.
                Topology topology = Topologies.GetValue(region, value => new Topology(value.Zones));
                bool hasBorderKey = TryBorderFailureKey(topology, from, to, start, goal, allowedMask, out BorderFailureKey borderKey);
                if (hasBorderKey && FailedBorders.TryGetValue(borderKey, out long borderUntil) && now < borderUntil)
                    return false;
                if (TryNextStepCore(region, from, to, start, goal, nav, out step, allowed, budget))
                {
                    SolvedSteps[key] = (step, now);
                    AutonomousZoneStepStore.Trim(SolvedSteps);
                    AutonomousZoneStepStore.MaybeSave(SolvedSteps, now);
                    if (hasBorderKey) FailedBorders.TryRemove(borderKey, out _);
                    return true;
                }
                if (budget?.Deferred == true)
                    return false;
                if (FailedSteps.Count > 50_000) AutonomousZoneStepStore.DropExpired(FailedSteps, now);
                FailedSteps[key] = now + FailedStepMemoryMilliseconds;
                if (hasBorderKey)
                {
                    if (FailedBorders.Count > 50_000) AutonomousZoneStepStore.DropExpired(FailedBorders, now);
                    FailedBorders[borderKey] = now + FailedStepMemoryMilliseconds;
                }
                return false;
            }
            finally
            {
                NavQueryProfile.Stop(NavQueryProfile.Kind.ZoneStep, profiled);
                NavQueryProfile.Leave(previousScope);
                if (--_stepDepth == 0) NavQueryProfile.NoteSite(callerFile, caller, profiled);
            }
        }

        [ThreadStatic] private static int _stepDepth;

        public static long RememberedSteps => SolvedSteps.Count + FailedSteps.Count + FailedBorders.Count;

        public const long FailedStepMemoryMilliseconds = 90_000;
        // Solved steps are shared the same way: a muster or raid sends dozens of bots from one town
        // toward one place, and each re-ran the same corridor proofs (zone steps were the main cost of
        // 113 of 138 AI turns over 300 ms in run 10).
        // Owner 2026-12-08: a zone crossing is fixed ground, so a solved step is kept for good (the value is the tick it was last
        // used), saved beside seams.json and read back at start (AutonomousZoneStepStore).
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(ushort, ushort, ushort, int, int, int, int, int, int),
            (AutonomousZoneBoundaryRouting.Step Step, long LastUsed)> SolvedSteps = new();

        public static int SolvedStepCount => SolvedSteps.Count;
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(ushort, ushort, ushort, int, int, int, int, int, int), long>
            FailedSteps = new();

        // A failed border search is a property of the ground, not of one member's exact spot. The
        // coarse cells keep it conservative while letting a group share the result.
        private readonly record struct BorderFailureKey(
            ushort Region, ushort From, ushort To, int AllowedMask,
            int StartArea, int GoalArea,
            int StartX, int StartY, int StartZ, int GoalX, int GoalY, int GoalZ,
            long FromRevision, long ToRevision);

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<BorderFailureKey, long> FailedBorders = new();

        private static bool TryBorderFailureKey(Topology topology, Zone from, Zone to, Vector3 start, Vector3 goal,
            int allowedMask, out BorderFailureKey key)
        {
            key = default;
            if (topology == null || !topology.Seams) return false;
            int? startArea = (LegacyStartAreaForAudit ? null : AreaFromNearestCrossing(topology, from, start)) ??
                AutonomousZoneRoads.AreaAt(from, start);
            int? goalArea = AutonomousZoneRoads.AreaAt(to, goal) ??
                AutonomousZoneSeams.MainArea(topology.RegionId, to.ID);
            if (startArea == null || goalArea == null) return false;
            key = new(topology.RegionId, from.ID, to.ID, allowedMask,
                startArea.Value, goalArea.Value,
                (int)start.X >> 11, (int)start.Y >> 11, (int)start.Z >> 10,
                (int)goal.X >> 12, (int)goal.Y >> 12, (int)goal.Z >> 10,
                NavigationGeometryRevision.Read(from), NavigationGeometryRevision.Read(to));
            return true;
        }

        private static bool TryNextStepCore(Region region, Zone from, Zone to, Vector3 start, Vector3 goal,
            IPathfindingMgr nav, out AutonomousZoneBoundaryRouting.Step step, Func<Zone, bool> allowed,
            ZoneStepBudget budget)
        {
            step = default;
            if (region == null || from == null || to == null || from == to || !nav.HasNavmesh(from)) return false;
            if (budget?.ShouldStop() == true) return false;
            // The direct Shannon/Silvermine -> Koalinth topology chooses a
            // high Lough Derg/Connacht seam near (319584,483264,11299).
            // Although each individual border is walkable, that Connacht
            // shelf has no connected continuation to Cliffs of Moher. Stage
            // the first two borders toward the installed lower Lough Derg
            // road instead. The ordinary final-zone corridor proof then
            // selects a low seam; no actor is moved or teleported here.
            if (region.ID == 200 && from.ID is 201 or 202 && to.ID == 203)
            {
                Vector3 road = new(342015, 498967, 4980);
                Zone via = region.GetZone((int)road.X, (int)road.Y);
                if (via != null && via != from && via != to && allowed?.Invoke(via) != false &&
                    TryNextStep(region, from, via, start, road, nav, out step, allowed, budget: budget)) return true;
            }
            // Same-XY altitude correction for planning only. The mover repairs
            // the actor on a failed raw path; never substitute another XY island.
            Vector3 raw = start;
            AutonomousNavigationSurface.TryFloor(nav, from, start, out start);
            Topology topology = Topologies.GetValue(region, key => new Topology(key.Zones));
            if (TryNextStep(topology, from, to, start, goal, nav, out step, allowed, budget)) return true;
            // Lough Gur's direct eastern seam reaches a Sheeroe cliff pocket; the main ground joins through the west end
            // of Bog of Cullen's northern border. The seam-area route above finds that crossing and goes straight there.
            // It used to be forced through a road point far south in Bog of Cullen first: the Cuuldurach raid walked
            // 30,000 units south and turned back (owner 2026-10-13; 36 Lough Gur > Sheeroe trips 5-40% shorter, none
            // longer). That staging stays as the fallback for a trip the route above cannot plan.
            if (region.ID == 200 && from.ID == 204 && to.ID == 216)
            {
                Vector3 road = new(361354, 750434, 4944);
                Zone via = region.GetZone((int)road.X, (int)road.Y);
                if (via != null && via != from && via != to && allowed?.Invoke(via) != false &&
                    TryNextStep(region, from, via, raw, road, nav, out step, allowed, budget: budget)) return true;
            }
            return false;
        }

        [ThreadStatic] private static List<string> _probeTrace;

        /// <summary>
        /// Tool (UT_ZoneStepProbe): the same zone-step planning over a plain zone list, without a live
        /// region (no region-specific road staging), with a trace of every edge and candidate tried.
        /// </summary>
        public static bool ProbeNextStep(IReadOnlyList<Zone> zones, ushort regionId, Zone from, Zone to, Vector3 start, Vector3 goal,
            IPathfindingMgr nav, out AutonomousZoneBoundaryRouting.Step step, List<string> trace, Func<Zone, bool> allowed = null)
        {
            _probeTrace = trace;
            try
            {
                AutonomousNavigationSurface.TryFloor(nav, from, start, out start);
                return TryNextStep(new Topology(zones, regionId), from, to, start, goal, nav, out step, allowed, budget: null);
            }
            finally { _probeTrace = null; }
        }

        // A height difference this small is already accepted by the corridor proof (48 units to the end).
        private const float ColumnFloorRetryHeight = 48f;

        /// <summary>
        /// Owner 2026-12-08: armies stopped and walked back and forth on the Emain Macha / Breifine border. The goal (the
        /// leader or a formation slot) and the start carry the actor's stored height, which drifts 300-1,100 units off the
        /// ground on hills; the corridor proof needs the end within 48 units, so every crossing failed (NoSafeZoneSeam) and
        /// the failure was remembered for the whole group. Probe on the live meshes: the same goal XY plans at the floor's
        /// height and fails 100 units above it; 5 of 6 logged failures plan with the goal on the floor, the 6th with the
        /// start on it. A plan that fails is tried once more from and to the floor in the same XY column.
        /// </summary>
        private static bool TryNextStep(Topology topology, Zone from, Zone to, Vector3 start, Vector3 goal, IPathfindingMgr nav,
            out AutonomousZoneBoundaryRouting.Step step, Func<Zone, bool> allowed, ZoneStepBudget budget)
        {
            if (TryNextStepOnce(topology, from, to, start, goal, nav, out step, allowed, budget)) return true;
            if (budget?.Deferred == true) return false;
            bool startMoved = AutonomousNavigationSurface.TryColumnFloor(nav, from, start, out Vector3 startFloor) &&
                MathF.Abs(startFloor.Z - start.Z) > ColumnFloorRetryHeight;
            bool goalMoved = AutonomousNavigationSurface.TryColumnFloor(nav, to, goal, out Vector3 goalFloor) &&
                MathF.Abs(goalFloor.Z - goal.Z) > ColumnFloorRetryHeight;
            if (!startMoved && !goalMoved) return false;
            _probeTrace?.Add($"retry on the column floor start={(startMoved ? startFloor : start)} goal={(goalMoved ? goalFloor : goal)}");
            return TryNextStepOnce(topology, from, to, startMoved ? startFloor : start, goalMoved ? goalFloor : goal,
                nav, out step, allowed, budget);
        }

        private static bool TryNextStepOnce(Topology topology, Zone from, Zone to, Vector3 start, Vector3 goal, IPathfindingMgr nav,
            out AutonomousZoneBoundaryRouting.Step step, Func<Zone, bool> allowed, ZoneStepBudget budget)
        {
            step = default;
            // A zone chain over borders where real ground meets (seam file) comes first; the full
            // border graph remains the fallback, so a border missing from the file never strands a bot.
            // A first border that failed in the seam pass for the same zone chain fails the same way
            // in the full pass (same start, goal, crossings and chain): it is skipped there.
            var failed = new HashSet<string>();
            if (budget?.ShouldStop() == true) return false;
            if (topology.SeamEdges != null && TryRoutes(topology, from, to, start, goal, nav, allowed, true, failed, out step, budget)) return true;
            if (budget?.Deferred == true) return false;
            return TryRoutes(topology, from, to, start, goal, nav, allowed, false, failed, out step, budget);
        }

        private static bool TryRoutes(Topology topology, Zone from, Zone to, Vector3 start, Vector3 goal, IPathfindingMgr nav,
            Func<Zone, bool> allowed, bool seamsOnly, HashSet<string> failed, out AutonomousZoneBoundaryRouting.Step step,
            ZoneStepBudget budget)
        {
            step = default;
            if (budget?.ShouldStop() == true) return false;
            // First the zone chain over connected ground (seam file area ids; the bot's and the goal's
            // ground from the zone road anchors). The zone-only search below excludes a failed first
            // border for good, so a chain whose first border is shared with a dead-end chain was never
            // tried: Shannon Estuary reaches the main Sheeroe Hills ground only through Lough Gur and
            // Bog of Cullen, but Shannon>Lough Gur was spent on the Lough Gur>Sheeroe ridge (2026-10-13).
            // An area chain that leaves a zone and comes back to it ([212>214>212>211]) is tried after the plain zone chains:
            // the bot's ground comes from the nearest road anchor, and a bot on Breifine's main ground, taken for a ledge,
            // was sent back to Emain Macha and from there into Breifine again, over and over, on the way to Dun Lamfhota
            // (route audit 2026-10-18). If the bot really stands on a ledge, the plain chains fail and the loop is taken.
            Zone[] deferredLoop = null;
            if (seamsOnly)
            {
                Zone[] grounded = FindAreaRoute(topology, from, to, start, goal, allowed);
                _probeTrace?.Add($"route areas [{string.Join(">", grounded.Select(z => z.ID))}]");
                if (grounded.Length >= 2 && grounded.Length <= 32 && grounded.Distinct().Count() < grounded.Length)
                    deferredLoop = grounded;
                else if (grounded.Length >= 2 && grounded.Length <= 32 && TryGetSharedEdge(from, grounded[1], out Edge first))
                {
                    if (budget?.ShouldStop() == true) return false;
                    string chain = string.Join(">", grounded.Select(z => z.ID));
                    if (nav.HasNavmesh(first.To) && TryEdgeStep(topology, first, grounded, start, goal, nav, out step, budget)) return true;
                    if (budget?.Deferred == true) return false;
                    failed.Add(chain);
                }
            }
            var excluded = new HashSet<Edge>();
            int maximumAlternatives = Math.Min(8,
                topology.Edges.TryGetValue(from, out Edge[] firstEdges) ? firstEdges.Length : 0);
            for (int alternative = 0; alternative < maximumAlternatives; alternative++)
            {
                if (budget?.ShouldStop() == true) return false;
                Zone[] route = FindZoneRoute(topology, from, to, excluded, allowed, seamsOnly);
                _probeTrace?.Add($"route seamsOnly={seamsOnly} [{string.Join(">", route.Select(z => z.ID))}]");
                if (route.Length < 2 || route.Length > 32) break;
                TryGetSharedEdge(from, route[1], out Edge edge);
                string chain = string.Join(">", route.Select(z => z.ID));
                if (!failed.Contains(chain) && nav.HasNavmesh(edge.To) && TryEdgeStep(topology, edge, route, start, goal, nav, out step, budget)) return true;
                if (budget?.Deferred == true) return false;
                excluded.Add(edge);
                failed.Add(chain);
            }
            if (deferredLoop != null && TryGetSharedEdge(from, deferredLoop[1], out Edge loopEdge))
            {
                if (budget?.ShouldStop() == true) return false;
                _probeTrace?.Add($"deferred loop [{string.Join(">", deferredLoop.Select(z => z.ID))}]");
                string chain = string.Join(">", deferredLoop.Select(z => z.ID));
                if (nav.HasNavmesh(loopEdge.To) && TryEdgeStep(topology, loopEdge, deferredLoop, start, goal, nav, out step, budget)) return true;
                if (budget?.Deferred == true) return false;
                failed.Add(chain);
            }
            return false;
        }

        /// <summary>
        /// Owner 2026-12-03: the central quarters are those of the walkable gap the seam file lists, not
        /// of the whole shared rectangle. On Emain Macha > Breifine the full edge is x 417,792..450,560
        /// but the listed crossings end at 441,760; the old band still called the eastern low crossing
        /// at 440,544 central, so groups heading to eastern Breifine crossed there instead of at the
        /// central pass. Without seam data the full edge stays as before.
        /// </summary>
        private static Edge WithSeamCentralBand(Topology topology, Edge edge)
        {
            if (topology?.Seams != true) return edge;
            AutonomousZoneSeams.Crossing[] crossings = AutonomousZoneSeams.For(topology.RegionId, edge.From.ID, edge.To.ID);
            if (crossings == null || crossings.Length == 0) return edge;
            float low = float.MaxValue, high = float.MinValue;
            foreach (AutonomousZoneSeams.Crossing crossing in crossings)
            {
                low = MathF.Min(low, crossing.Along);
                high = MathF.Max(high, crossing.Along);
            }
            if (high - low < 256f) return edge;
            (float centralLow, float centralHigh) = CentralBand(low, high);
            return edge.WithCentralBand(centralLow, centralHigh);
        }

        /// <summary>The continuous walkable gaps of a border, cached with the topology; null when the border has no area data.</summary>
        private static SeamGap[] SeamGaps(Topology topology, Edge edge)
        {
            if (topology?.Seams != true) return null;
            lock (topology.SeamGapCache)
                if (topology.SeamGapCache.TryGetValue(edge, out SeamGap[] cached)) return cached;
            AutonomousZoneSeams.Crossing[] listed = AutonomousZoneSeams.For(topology.RegionId, edge.From.ID, edge.To.ID);
            SeamGap[] gaps = null;
            if (listed != null && listed.Length > 0 &&
                !listed.Any(c => c.InsideArea < 0 || c.OutsideArea < 0))
                gaps = BuildSeamGaps(listed);
            lock (topology.SeamGapCache) topology.SeamGapCache[edge] = gaps;
            return gaps;
        }

        private static float Along(Edge edge, Vector3 point) => edge.Vertical ? point.Y : point.X;

        /// <summary>A listed candidate finds its gap by the two walkable area ids and by its listed position.</summary>
        private static SeamGap? GapForListed(Topology topology, Edge edge, float listedAlong,
            int insideArea, int outsideArea)
        {
            SeamGap[] gaps = SeamGaps(topology, edge);
            if (gaps == null) return null;
            SeamGap? best = null;
            float bestDistance = float.MaxValue;
            foreach (SeamGap gap in gaps)
            {
                if (gap.InsideArea != insideArea || gap.OutsideArea != outsideArea) continue;
                if (!gap.ContainsAlong(listedAlong)) continue;
                float distance = gap.CentreDistance(listedAlong);
                if (distance < bestDistance) { best = gap; bestDistance = distance; }
            }
            return best;
        }

        /// <summary>An unlisted or direct candidate finds its gap by position (96 along) and height (160).</summary>
        private static SeamGap? GapAt(Topology topology, Edge edge, AutonomousZoneBoundaryRouting.Step candidate) =>
            GapAtAlong(topology, edge, Along(edge, candidate.Inside), candidate.Inside.Z);

        private static SeamGap? GapAtAlong(Topology topology, Edge edge, float along, float z)
        {
            SeamGap[] gaps = SeamGaps(topology, edge);
            if (gaps == null) return null;
            SeamGap? best = null;
            float bestDistance = float.MaxValue;
            foreach (SeamGap gap in gaps)
            {
                if (along < gap.Low - 96f || along > gap.High + 96f) continue;
                bool heightMatch = false;
                foreach (AutonomousZoneSeams.Crossing crossing in gap.Crossings)
                    if (MathF.Abs(crossing.Along - along) <= 96f &&
                        MathF.Abs(crossing.InsideZ - z) <= 160f)
                    {
                        heightMatch = true;
                        break;
                    }
                if (!heightMatch) continue;
                float distance = gap.CentreDistance(along);
                if (distance < bestDistance) { best = gap; bestDistance = distance; }
            }
            return best;
        }

        private static bool CandidateIsCentral(Topology topology, Edge edge, Edge fallbackEdge,
            AutonomousZoneBoundaryRouting.Step candidate, bool listed, float listedAlong,
            int insideArea, int outsideArea, out SeamGap? gap)
        {
            gap = listed
                ? GapForListed(topology, edge, listedAlong, insideArea, outsideArea)
                : GapAt(topology, edge, candidate);
            if (gap is { } found)
                return found.IsCentral(listed ? listedAlong : Along(edge, candidate.Inside), candidate.Inside.Z);
            return fallbackEdge.IsCentral(candidate.Inside);
        }

        private static float CandidateGapDistance(SeamGap? gap, Edge edge,
            AutonomousZoneBoundaryRouting.Step candidate) =>
            gap is { } found ? found.CentreDistance(Along(edge, candidate.Inside)) : float.MaxValue;

        // The per-area first filter uses the same shared key order as CompareCandidates:
        // central, allowed margin, own-gap centre distance (outer candidates only), score.
        public static int ComparePick(bool centralA, bool onMarginA, bool hasGapA, float gapDistanceA, float scoreA,
            bool centralB, bool onMarginB, bool hasGapB, float gapDistanceB, float scoreB)
        {
            int compare = (centralA ? 0 : 2).CompareTo(centralB ? 0 : 2);
            if (compare != 0) return compare;
            compare = (onMarginA ? 0 : 1).CompareTo(onMarginB ? 0 : 1);
            if (compare != 0) return compare;
            if (!centralA && !centralB && hasGapA && hasGapB)
            {
                compare = gapDistanceA.CompareTo(gapDistanceB);
                if (compare != 0) return compare;
            }
            return scoreA.CompareTo(scoreB);
        }

        private static bool TryEdgeStep(Topology topology, Edge edge, Zone[] route, Vector3 start, Vector3 goal,
            IPathfindingMgr nav, out AutonomousZoneBoundaryRouting.Step step, ZoneStepBudget budget)
        {
            step = default;
            if (budget?.ShouldStop() == true) return false;
            Edge centralEdge = WithSeamCentralBand(topology, edge);
            int goalArea = AutonomousZoneRoads.AreaAt(edge.To, goal) ??
                AutonomousZoneSeams.MainArea(topology.RegionId, edge.To.ID) ?? 0;
            var solvedKey = new SolvedBorderKey(topology.RegionId, edge.From.ID, edge.To.ID, RouteHash(route),
                goalArea, (int)goal.X >> 11, (int)goal.Y >> 11, Contains(edge.To, goal), RouteRevisionHash(route));
            if (SolvedBorders.TryGetValue(solvedKey, out SolvedBorder remembered))
            {
                if (ValidateSolvedBorder(nav, edge, start, goal, remembered))
                {
                    step = remembered.Step;
                    return true;
                }
                SolvedBorders.TryRemove(solvedKey, out _);
            }
            // Prefer the direct intersection when it is legal. Unlike the old
            // chord, clamp it to the actual shared edge (never an empty map gap).
            float delta = edge.Vertical ? goal.X - start.X : goal.Y - start.Y;
            float t = Math.Abs(delta) > 0.001f ? Math.Clamp((edge.Border - (edge.Vertical ? start.X : start.Y)) / delta, 0, 1) : 0;
            float coordinate = edge.Vertical ? start.Y + (goal.Y - start.Y) * t : start.X + (goal.X - start.X) * t;
            var candidates = new List<(AutonomousZoneBoundaryRouting.Step Step, bool Listed, float ListedAlong, int InsideArea, int OutsideArea)>();
            bool Resolve(AutonomousZoneBoundaryRouting.Step raw, out AutonomousZoneBoundaryRouting.Step resolved)
            {
                return AutonomousZoneBoundaryRouting.TryResolveHeights(raw.Inside, raw.Outside,
                    p => nav.GetClosestPoint(edge.From, p, 64, 64, 4096, nav.DefaultFilters),
                    p => nav.GetClosestPoint(edge.To, p, 64, 64, 4096, nav.DefaultFilters), out resolved) &&
                    Contains(edge.From, resolved.Inside) && Contains(edge.To, resolved.Outside);
            }
            // Crossings known to join real ground (seam file) are tried first, nearest first; the
            // direct crossing and the usual border samples remain as the fallback.
            // Only crossings whose far-side ground continues, area by area, along the planned zone
            // chain (seam file area ids; several separate real networks share some borders).
            if (budget?.ShouldStop() == true) return false;
            SeamStep[][] areas = SeamAreas(topology, edge, nav);
            List<SeamStep> fallbackSeams = null;
            if (areas != null)
            {
                // At most two per near-side area, best area first: crossings of one area share the
                // bot's reachability, so one unreachable area (a separate hillside in the same zone,
                // Salisbury Plains toward Black Mtns South) cannot use up every candidate. Groups
                // are cached per border; only the two best of each are picked here (no sorting of
                // every listed point: it was a top allocator).
                var reaches = new Dictionary<int, bool>();
                var reachesMain = new Dictionary<int, bool?>();
                var picks = new List<(bool Central, bool OnMargin, bool HasGap, float GapDistance, float Score, SeamStep First, SeamStep? Second)>();
                foreach (SeamStep[] group in areas)
                {
                    SeamStep? best = null, next = null;
                    bool bestCentral = false, nextCentral = false;
                    bool bestOnMargin = false, nextOnMargin = false;
                    bool bestHasGap = false, nextHasGap = false;
                    float bestGapDistance = float.MaxValue, nextGapDistance = float.MaxValue;
                    float bestScore = float.MaxValue, nextScore = float.MaxValue;
                    foreach (SeamStep s in group)
                    {
                        if (!(reaches.TryGetValue(s.OutsideArea, out bool known) ? known
                                : reaches[s.OutsideArea] = ChainContinues(topology, route, s.OutsideArea))) continue;
                        SeamGap? seamGap = GapForListed(topology, edge, s.Along, s.InsideArea, s.OutsideArea);
                        bool central = seamGap is { } gap
                            ? gap.IsCentral(s.Along, s.Step.Inside.Z)
                            : centralEdge.IsCentral(s.Step.Inside);
                        bool onMargin = AutonomousFrontierBorder.SeamPenalty(edge.From, s.Step.Inside,
                            edge.To, s.Step.Outside) <= 0f;
                        bool hasGap = seamGap is not null;
                        float gapDistance = hasGap ? seamGap.Value.CentreDistance(s.Along) : float.MaxValue;
                        float score = Vector3.DistanceSquared(start, s.Step.Inside) + Vector3.DistanceSquared(s.Step.Outside, goal);
                        if (ComparePick(central, onMargin, hasGap, gapDistance, score,
                                bestCentral, bestOnMargin, bestHasGap, bestGapDistance, bestScore) < 0)
                        {
                            next = best; nextCentral = bestCentral; nextOnMargin = bestOnMargin; nextHasGap = bestHasGap;
                            nextGapDistance = bestGapDistance; nextScore = bestScore;
                            best = s; bestCentral = central; bestOnMargin = onMargin; bestHasGap = hasGap;
                            bestGapDistance = gapDistance; bestScore = score;
                        }
                        else if (ComparePick(central, onMargin, hasGap, gapDistance, score,
                                     nextCentral, nextOnMargin, nextHasGap, nextGapDistance, nextScore) < 0)
                        {
                            next = s; nextCentral = central; nextOnMargin = onMargin; nextHasGap = hasGap;
                            nextGapDistance = gapDistance; nextScore = score;
                        }
                    }
                    if (best.HasValue)
                        picks.Add((bestCentral, bestOnMargin, bestHasGap, bestGapDistance, bestScore, best.Value, next));
                }
                // Prefer crossings whose ground reaches the destination zone's main area when any does:
                // ridge networks touch several borders yet never reach the camps (run 15: 102 failures on
                // the East Svealand plateau above Vale of Mularn).
                foreach (var pick in picks)
                    if (!reachesMain.ContainsKey(pick.First.OutsideArea))
                        reachesMain[pick.First.OutsideArea] = ChainReachesMain(topology, route, pick.First.OutsideArea);
                if (picks.Any(pick => reachesMain[pick.First.OutsideArea] == true))
                    picks.RemoveAll(pick => reachesMain[pick.First.OutsideArea] == false);
                picks.Sort((a, b) => ComparePick(a.Central, a.OnMargin, a.HasGap, a.GapDistance, a.Score,
                    b.Central, b.OnMargin, b.HasGap, b.GapDistance, b.Score));
                foreach (var pick in picks)
                {
                    if (candidates.Count >= SeamCandidates) break;
                    candidates.Add((pick.First.Step, true, pick.First.Along, pick.First.InsideArea, pick.First.OutsideArea));
                    if (pick.Second.HasValue && candidates.Count < SeamCandidates)
                        candidates.Add((pick.Second.Value.Step, true, pick.Second.Value.Along,
                            pick.Second.Value.InsideArea, pick.Second.Value.OutsideArea));
                }
                // Last of all, after every crossing tried before (so no route that worked changes), the two best of each
                // near/far ground pair not picked above.
                if (SeamPairAreas(topology, edge, nav) is { } pairs)
                {
                    var extra = new List<(bool Central, bool OnMargin, bool HasGap, float GapDistance, float Score, SeamStep Step)>();
                    foreach (SeamStep[] group in pairs)
                    {
                        if (group.Length == 0 || !(reaches.TryGetValue(group[0].OutsideArea, out bool known) ? known
                                : reaches[group[0].OutsideArea] = ChainContinues(topology, route, group[0].OutsideArea))) continue;
                        if (!reachesMain.TryGetValue(group[0].OutsideArea, out bool? main))
                            reachesMain[group[0].OutsideArea] = main = ChainReachesMain(topology, route, group[0].OutsideArea);
                        if (main == false) continue;
                        SeamStep? best = null, next = null;
                        bool bestCentral = false, nextCentral = false;
                        bool bestOnMargin = false, nextOnMargin = false;
                        bool bestHasGap = false, nextHasGap = false;
                        float bestGapDistance = float.MaxValue, nextGapDistance = float.MaxValue;
                        float bestScore = float.MaxValue, nextScore = float.MaxValue;
                        foreach (SeamStep s in group)
                        {
                            SeamGap? seamGap = GapForListed(topology, edge, s.Along, s.InsideArea, s.OutsideArea);
                            bool central = seamGap is { } gap
                                ? gap.IsCentral(s.Along, s.Step.Inside.Z)
                                : centralEdge.IsCentral(s.Step.Inside);
                            bool onMargin = AutonomousFrontierBorder.SeamPenalty(edge.From, s.Step.Inside,
                                edge.To, s.Step.Outside) <= 0f;
                            bool hasGap = seamGap is not null;
                            float gapDistance = hasGap ? seamGap.Value.CentreDistance(s.Along) : float.MaxValue;
                            float score = Vector3.DistanceSquared(start, s.Step.Inside) + Vector3.DistanceSquared(s.Step.Outside, goal);
                            if (ComparePick(central, onMargin, hasGap, gapDistance, score,
                                    bestCentral, bestOnMargin, bestHasGap, bestGapDistance, bestScore) < 0)
                            {
                                next = best; nextCentral = bestCentral; nextOnMargin = bestOnMargin; nextHasGap = bestHasGap;
                                nextGapDistance = bestGapDistance; nextScore = bestScore;
                                best = s; bestCentral = central; bestOnMargin = onMargin; bestHasGap = hasGap;
                                bestGapDistance = gapDistance; bestScore = score;
                            }
                            else if (ComparePick(central, onMargin, hasGap, gapDistance, score,
                                         nextCentral, nextOnMargin, nextHasGap, nextGapDistance, nextScore) < 0)
                            {
                                next = s; nextCentral = central; nextOnMargin = onMargin; nextHasGap = hasGap;
                                nextGapDistance = gapDistance; nextScore = score;
                            }
                        }
                        if (best.HasValue && !candidates.Exists(c => c.Step.Equals(best.Value.Step)))
                            extra.Add((bestCentral, bestOnMargin, bestHasGap, bestGapDistance, bestScore, best.Value));
                        if (next.HasValue && !candidates.Exists(c => c.Step.Equals(next.Value.Step)))
                            extra.Add((nextCentral, nextOnMargin, nextHasGap, nextGapDistance, nextScore, next.Value));
                    }
                    extra.Sort((a, b) => ComparePick(a.Central, a.OnMargin, a.HasGap, a.GapDistance, a.Score,
                        b.Central, b.OnMargin, b.HasGap, b.GapDistance, b.Score));
                    fallbackSeams = extra.Take(SeamCandidates).Select(pick => pick.Step).ToList();
                }
            }
            AutonomousZoneBoundaryRouting.Step? lastResort = null;
            if (budget?.ShouldStop() == true) return false;
            SeamGap? directGap = GapAtAlong(topology, edge, coordinate, start.Z);
            if (directGap is { HasCentralBand: true } directBand)
            {
                if (Resolve(edge.AtBand(coordinate, start.Z, directBand.CentralLow, directBand.CentralHigh),
                        out var centralDirect))
                    candidates.Add((centralDirect, false, 0f, -1, -1));
            }
            else if (directGap == null && Resolve(centralEdge.AtCentral(coordinate, start.Z), out var fallbackDirect))
                candidates.Add((fallbackDirect, false, 0f, -1, -1));
            if (Resolve(edge.At(coordinate, start.Z), out var outerDirect) &&
                !CandidateIsCentral(topology, edge, centralEdge, outerDirect, false, 0f, -1, -1, out _))
                candidates.Add((outerDirect, false, 0f, -1, -1));
            if (budget?.ShouldStop() == true) return false;
            foreach (var sample in Samples(topology, edge, start.Z, nav))
                candidates.Add((sample, false, 0f, -1, -1));
            _probeTrace?.Add($" edge {edge.From.ID}>{edge.To.ID} start={start} seams={candidates.Count(c => c.Listed)} candidates={candidates.Count}");
            // Test a bounded but broad sample set.  The old four-candidate
            // limit routinely discarded the only walkable seam on large zone
            // borders, producing a false "no connected seam" and a new goal
            // even though the mesh had a valid crossing farther along the
            // border.  This is only reached when a boundary step is first
            // planned; the selected step is then retained by the mover.
            var ordered = new List<EdgeCandidate>(candidates.Count + (fallbackSeams?.Count ?? 0));
            foreach (var (candidate, listed, listedAlong, insideArea, outsideArea) in candidates)
            {
                bool central = CandidateIsCentral(topology, edge, centralEdge, candidate, listed, listedAlong,
                    insideArea, outsideArea, out SeamGap? gap);
                ordered.Add(new EdgeCandidate(candidate, listed, false, central,
                    AutonomousFrontierBorder.SeamPenalty(edge.From, candidate.Inside, edge.To, candidate.Outside) <= 0f,
                    gap is not null,
                    CandidateGapDistance(gap, edge, candidate),
                    Vector3.DistanceSquared(start, candidate.Inside) + Vector3.DistanceSquared(candidate.Outside, goal)));
            }
            if (fallbackSeams != null)
                foreach (SeamStep seam in fallbackSeams)
                {
                    bool central = CandidateIsCentral(topology, edge, centralEdge, seam.Step, true, seam.Along,
                        seam.InsideArea, seam.OutsideArea, out SeamGap? gap);
                    ordered.Add(new EdgeCandidate(seam.Step, true, true, central,
                        AutonomousFrontierBorder.SeamPenalty(edge.From, seam.Step.Inside, edge.To, seam.Step.Outside) <= 0f,
                        gap is not null,
                        CandidateGapDistance(gap, edge, seam.Step),
                        Vector3.DistanceSquared(start, seam.Step.Inside) + Vector3.DistanceSquared(seam.Step.Outside, goal)));
                }
            ordered.Sort(CompareCandidates);
            budget?.StartClock();
            bool firstCandidate = true;
            foreach (EdgeCandidate entry in ordered)
            {
                if (!firstCandidate && budget?.ShouldStop() == true) return false;
                firstCandidate = false;
                AutonomousZoneBoundaryRouting.Step candidate = entry.Step;
                bool listed = entry.Listed;
                // With seam data an unlisted crossing takes the area of the listed point at the same
                // spot: none means it is not on real ground, and passing through, its ground must
                // continue along the zone chain. Checked first: data lookups, no corridor proofs.
                int? area = listed ? null : SeamAreaAt(topology, edge, candidate);
                if (area == NoSeamArea || area is int known && !Contains(edge.To, goal) && !ChainContinues(topology, route, known))
                {
                    _probeTrace?.Add($"  {edge.From.ID}>{edge.To.ID} sample {candidate.Outside} not on continuing ground");
                    continue;
                }
                // Only crossings the seam file lists (proven real ground) may use the zone road graph.
                if (!HasCompleteCorridor(nav, edge.From, start, candidate.Inside, listed))
                {
                    _probeTrace?.Add($"  {edge.From.ID}>{edge.To.ID} {(listed ? "seam" : "sample")} {candidate.Inside} no corridor from start");
                    continue;
                }
                // When this crossing enters the destination zone, also prove
                // that its outside point belongs to the same walkable component
                // as the actual goal. A geometrically valid border sample can
                // otherwise drop a bot onto an isolated hill/ledge and make the
                // final leg retry forever (the Branelaedan Lough Derg case).
                if (Contains(edge.To, goal) &&
                    !HasCompleteCorridor(nav, edge.To, candidate.Outside, goal, listed))
                {
                    _probeTrace?.Add($"  {edge.From.ID}>{edge.To.ID} {(listed ? "seam" : "sample")} {candidate.Outside} no corridor to goal");
                    continue;
                }
                // Passing through: the far side must also reach a crossing of the next zone on
                // the way. With every client wall in the meshes a geometrically valid border
                // sample can sit on a walled-off mountain shelf (Bri Leith and Camelot Hills
                // seams at y=483392, 2026-10-06) from which nothing continues.
                // A crossing listed in the seam file is already proven to be on real ground; a
                // whole-zone corridor proof is longer than the corridor check can verify
                // (Cruachan Gorge, 2026-10-06). Unlisted fallback crossings still get the check.
                // Without seam area data the one-zone corridor look-ahead below still applies.
                if (!listed && area == null && !Contains(edge.To, goal) && !ContinuesToward(topology, edge, candidate.Outside, goal, nav))
                {
                    _probeTrace?.Add($"  {edge.From.ID}>{edge.To.ID} sample {candidate.Outside} does not continue");
                    continue;
                }
                // A crossing on listed ground whose far-side ground the seam file says continues, yet from which the mesh reaches no
                // crossing of the next border, is kept for last: Lough Derg's ledge at y=486688 (Bri Leith side) sent a bot
                // back across the border again and again (2026-11-07). Never refused, so no route that worked is lost.
                if ((listed || area != null) && !Contains(edge.To, goal) && !ContinuesPlanned(topology, edge, candidate.Outside, goal, nav, route))
                {
                    _probeTrace?.Add($"  {edge.From.ID}>{edge.To.ID} {(listed ? "seam" : "sample")} {candidate.Outside} reaches no crossing of the next border; kept for last");
                    lastResort ??= candidate;
                    continue;
                }
                _probeTrace?.Add($"  {edge.From.ID}>{edge.To.ID} {(listed ? "seam" : "sample")} chosen {candidate.Inside} > {candidate.Outside}");
                if (entry.Listed && !entry.Fallback && entry.Central && entry.OnMargin)
                {
                    if (SolvedBorders.Count >= SolvedBorderCacheLimit) SolvedBorders.Clear();
                    SolvedBorders[solvedKey] = new SolvedBorder(candidate, true);
                }
                step = candidate;
                return true;
            }
            if (lastResort.HasValue)
            {
                _probeTrace?.Add($"  {edge.From.ID}>{edge.To.ID} seam chosen (last resort) {lastResort.Value.Inside} > {lastResort.Value.Outside}");
                step = lastResort.Value;
                return true;
            }
            return false;
        }

        public readonly record struct EdgeCandidate(AutonomousZoneBoundaryRouting.Step Step, bool Listed, bool Fallback,
            bool Central, bool OnMargin, bool HasGap, float GapCentreDistance, float Score);

        public static int CompareCandidates(EdgeCandidate a, EdgeCandidate b)
        {
            // Owner 2026-11-24: central first, then the allowed margin, then the outer fallback,
            // then a listed seam. Between two outer candidates the distance from the centre of
            // the own gap comes before the score; central candidates are decided by the score.
            // Kept as ordered keys: never a summed float penalty.
            int compare = (a.Central ? 0 : 2).CompareTo(b.Central ? 0 : 2);
            if (compare != 0) return compare;
            compare = (a.OnMargin ? 0 : 1).CompareTo(b.OnMargin ? 0 : 1);
            if (compare != 0) return compare;
            compare = (a.Fallback ? 1 : 0).CompareTo(b.Fallback ? 1 : 0);
            if (compare != 0) return compare;
            compare = (a.Listed ? 0 : 1).CompareTo(b.Listed ? 0 : 1);
            if (compare != 0) return compare;
            if (!a.Central && !b.Central && a.HasGap && b.HasGap)
            {
                compare = a.GapCentreDistance.CompareTo(b.GapCentreDistance);
                if (compare != 0) return compare;
            }
            return a.Score.CompareTo(b.Score);
        }

        /// <summary>
        /// Owner 2026-12-01: reuse a crossing another bot already proved for the same border,
        /// planned route, goal area and mesh revision. The current bot still proves its own
        /// start-to-seam corridor and, on the final border, the seam-to-goal corridor; an invalid
        /// cached crossing is discarded and the ordinary search runs.
        /// </summary>
        private static bool ValidateSolvedBorder(IPathfindingMgr nav, Edge edge, Vector3 start, Vector3 goal,
            SolvedBorder remembered)
        {
            if (!HasCompleteCorridor(nav, edge.From, start, remembered.Step.Inside, remembered.Listed))
                return false;
            return !Contains(edge.To, goal) ||
                   HasCompleteCorridor(nav, edge.To, remembered.Step.Outside, goal, remembered.Listed);
        }

        private static uint RouteHash(Zone[] route)
        {
            uint hash = 2166136261;
            foreach (Zone zone in route)
            {
                hash ^= zone.ID;
                hash *= 16777619;
            }
            return hash;
        }

        // A door or mesh change in ANY zone of the planned chain invalidates the remembered crossing,
        // so its continuation checks (which use the following zones) are re-run rather than bypassed.
        private static long RouteRevisionHash(Zone[] route)
        {
            ulong hash = 14695981039346656037UL;
            foreach (Zone zone in route)
            {
                hash ^= (ulong)NavigationGeometryRevision.Read(zone);
                hash *= 1099511628211UL;
            }
            return unchecked((long)hash);
        }

        private static bool Resolve(Edge edge, IPathfindingMgr nav, AutonomousZoneBoundaryRouting.Step raw,
            out AutonomousZoneBoundaryRouting.Step resolved) =>
            AutonomousZoneBoundaryRouting.TryResolveHeights(raw.Inside, raw.Outside,
                p => nav.GetClosestPoint(edge.From, p, 64, 64, 4096, nav.DefaultFilters),
                p => nav.GetClosestPoint(edge.To, p, 64, 64, 4096, nav.DefaultFilters), out resolved) &&
            Contains(edge.From, resolved.Inside) && Contains(edge.To, resolved.Outside);

        // Cache at most 32 height bands per shared edge; bounded memory even
        // after many bots/camps. Sampling is geometry work, never world scans.
        private static AutonomousZoneBoundaryRouting.Step[] Samples(Topology topology, Edge edge, float z, IPathfindingMgr nav)
        {
            int height = Math.Clamp((int)z / 1024, 0, 31);
            AutonomousZoneBoundaryRouting.Step[] samples;
            lock (topology.Samples)
                topology.Samples.TryGetValue((edge, height), out samples);
            if (samples != null) return samples;
            // Native projections can take time. Do not hold the region's
            // shared seam-cache lock while another worker needs a route.
            var valid = new List<AutonomousZoneBoundaryRouting.Step>();
            for (int i = 0; i <= 32; i++)
            {
                float along = edge.Low + 96 + (edge.High - edge.Low - 192) * i / 32;
                if (Resolve(edge, nav, edge.At(along, height * 1024 + 512), out var sample)) valid.Add(sample);
            }
            samples = valid.ToArray();
            lock (topology.Samples)
                topology.Samples.TryAdd((edge, height), samples);
            return samples;
        }

        public const int ContinuationChecks = 4;
        public const int SeamCandidates = 24;
        public const int SeamsPerArea = 2;

        /// <summary>A listed crossing snapped to the meshes, with the walkable area id on each side (-1: unknown).</summary>
        private readonly record struct SeamStep(AutonomousZoneBoundaryRouting.Step Step, int InsideArea, int OutsideArea,
            float Along);

        /// <summary>
        /// True when the ground on the far side of a crossing (its area in route[1]) continues through
        /// every following border of the route by the seam file's area ids. Unknown data passes.
        /// </summary>
        private static bool ChainContinues(Topology topology, Zone[] route, int outsideArea)
        {
            if (outsideArea < 0) return true;
            var areas = new HashSet<int> { outsideArea };
            for (int i = 1; i + 1 < route.Length; i++)
            {
                AutonomousZoneSeams.Crossing[] next = AutonomousZoneSeams.For(topology.RegionId, route[i].ID, route[i + 1].ID);
                if (next == null || next.Any(c => c.InsideArea < 0)) return true;
                var reached = new HashSet<int>(next.Where(c => areas.Contains(c.InsideArea)).Select(c => c.OutsideArea));
                if (reached.Count == 0) return false;
                areas = reached;
            }
            return true;
        }

        /// <summary>
        /// Whether the ground past a crossing (its area in route[1]) reaches the main area of the route's
        /// last zone through the seam file's area ids; null when the file has no main area or area data.
        /// </summary>
        private static bool? ChainReachesMain(Topology topology, Zone[] route, int outsideArea)
        {
            if (outsideArea < 0 || route.Length < 2) return null;
            int? main = AutonomousZoneSeams.MainArea(topology.RegionId, route[^1].ID);
            if (main == null) return null;
            var areas = new HashSet<int> { outsideArea };
            for (int i = 1; i + 1 < route.Length; i++)
            {
                AutonomousZoneSeams.Crossing[] next = AutonomousZoneSeams.For(topology.RegionId, route[i].ID, route[i + 1].ID);
                if (next == null || next.Any(c => c.InsideArea < 0)) return null;
                var reached = new HashSet<int>(next.Where(c => areas.Contains(c.InsideArea)).Select(c => c.OutsideArea));
                if (reached.Count == 0) return false;
                areas = reached;
            }
            return areas.Contains(main.Value);
        }

        private const int NoSeamArea = int.MinValue;

        /// <summary>
        /// The far-side area of the listed seam point at a crossing's spot (within 96 along the border
        /// and 160 in height); <see cref="NoSeamArea"/> when the border is listed but no point matches
        /// (not on real ground); null when the border has no area data (older file or no seam data).
        /// </summary>
        private static int? SeamAreaAt(Topology topology, Edge edge, AutonomousZoneBoundaryRouting.Step candidate)
        {
            if (!topology.Seams) return null;
            AutonomousZoneSeams.Crossing[] listed = AutonomousZoneSeams.For(topology.RegionId, edge.From.ID, edge.To.ID);
            if (listed == null || listed.Length == 0 || listed[0].InsideArea < 0) return null;
            float along = edge.Vertical ? candidate.Inside.Y : candidate.Inside.X;
            foreach (var point in listed)
                if (MathF.Abs(point.Along - along) <= 96 && MathF.Abs(point.InsideZ - candidate.Inside.Z) <= 160)
                    return point.OutsideArea;
            return NoSeamArea;
        }

        /// <summary>The listed crossings of a border grouped by near-side area (cached with the steps).</summary>
        private static SeamStep[][] SeamAreas(Topology topology, Edge edge, IPathfindingMgr nav)
        {
            if (!topology.Seams) return null;
            lock (topology.SeamAreas)
                if (topology.SeamAreas.TryGetValue(edge, out var cached)) return cached;
            SeamStep[] steps = SeamSteps(topology, edge, nav);
            SeamStep[][] grouped = steps?.GroupBy(s => s.InsideArea).Select(g => g.ToArray()).ToArray();
            lock (topology.SeamAreas) topology.SeamAreas[edge] = grouped;
            return grouped;
        }

        /// <summary>
        /// The listed crossings grouped by the ground on both sides (cached): the fallback picks after the per-area ones.
        /// At Vindsaul Faste every crossing from Yggdra Forest starts on the same ground, and the two best of that group
        /// led into sealed tower rooms on the West Svealand side, so its main ground was never tried (2026-10-18 probe).
        /// </summary>
        private static SeamStep[][] SeamPairAreas(Topology topology, Edge edge, IPathfindingMgr nav)
        {
            if (!topology.Seams) return null;
            lock (topology.SeamPairAreas)
                if (topology.SeamPairAreas.TryGetValue(edge, out var cached)) return cached;
            SeamStep[] steps = SeamSteps(topology, edge, nav);
            SeamStep[][] grouped = steps?.GroupBy(s => (s.InsideArea, s.OutsideArea)).Select(g => g.ToArray()).ToArray();
            lock (topology.SeamPairAreas) topology.SeamPairAreas[edge] = grouped;
            return grouped;
        }

        /// <summary>The listed real-ground crossings of a border, snapped to the meshes once and cached.</summary>
        private static SeamStep[] SeamSteps(Topology topology, Edge edge, IPathfindingMgr nav)
        {
            if (!topology.Seams) return null;
            lock (topology.SeamSteps)
                if (topology.SeamSteps.TryGetValue(edge, out var cached)) return cached;
            AutonomousZoneSeams.Crossing[] listed = AutonomousZoneSeams.For(topology.RegionId, edge.From.ID, edge.To.ID);
            if (listed == null) return null;
            var steps = new List<SeamStep>(listed.Length / 2 + 1);
            // Every second listed point (128 units apart) is plenty and halves the snapping work.
            for (int i = 0; i < listed.Length; i += 2)
            {
                var raw = edge.At(listed[i].Along, listed[i].InsideZ);
                raw = new(raw.Inside with { Z = listed[i].InsideZ }, raw.Outside with { Z = listed[i].OutsideZ });
                if (Resolve(edge, nav, raw, out var step))
                    steps.Add(new(step, listed[i].InsideArea, listed[i].OutsideArea, listed[i].Along));
            }
            var result = steps.ToArray();
            lock (topology.SeamSteps) topology.SeamSteps[edge] = result;
            return result;
        }

        /// <summary>
        /// One zone of look-ahead: from a crossing's far side, a complete corridor to at least one of
        /// the next border's crossings toward the goal (the closest few only). Unknown topology passes.
        /// </summary>
        private static bool ContinuesToward(Topology topology, Edge edge, Vector3 outside, Vector3 goal, IPathfindingMgr nav,
            Zone[] planned = null)
        {
            Zone goalZone = topology.Zones.FirstOrDefault(zone => Contains(zone, goal));
            if (goalZone == null || goalZone == edge.To || !nav.HasNavmesh(edge.To)) return true;
            // The planned chain says which border comes next; without it the shortest zone route does.
            Zone[] route = planned != null && planned.Length >= 3 && planned[1] == edge.To
                ? planned[1..] : FindZoneRoute(topology, edge.To, goalZone, null);
            if (route.Length < 2 || !TryGetSharedEdge(edge.To, route[1], out Edge next) || !nav.HasNavmesh(next.To)) return true;
            var listedSteps = SeamSteps(topology, next, nav);
            // With a planned chain only the crossings the next leg itself may take count: those whose far-side ground
            // reaches the last zone's main area (a crossing the bot can reach but the next leg refuses proves nothing).
            if (planned != null && listedSteps != null)
            {
                var useful = listedSteps.Where(s => ChainReachesMain(topology, route, s.OutsideArea) != false).ToArray();
                if (useful.Length > 0) listedSteps = useful;
            }
            var samples = listedSteps?.Select(s => s.Step).ToArray() ?? Samples(topology, next, outside.Z, nav);
            if (samples.Length == 0) return true;
            foreach (var sample in samples.OrderBy(s => Vector3.DistanceSquared(outside, s.Inside) + Vector3.DistanceSquared(s.Outside, goal))
                         .Take(ContinuationChecks))
                if (HasCompleteCorridor(nav, edge.To, outside, sample.Inside)) return true;
            return false;
        }

        /// <summary>The planned-chain look-ahead, remembered: the answer is the same for every bot at the same crossing.</summary>
        private static bool ContinuesPlanned(Topology topology, Edge edge, Vector3 outside, Vector3 goal, IPathfindingMgr nav, Zone[] route)
        {
            var key = (edge, string.Join(">", route.Select(z => z.ID)), outside, NavigationGeometryRevision.Read(edge.To));
            lock (topology.LookAhead)
                if (topology.LookAhead.TryGetValue(key, out bool known)) return known;
            bool answer = ContinuesToward(topology, edge, outside, goal, nav, route);
            lock (topology.LookAhead)
            {
                if (topology.LookAhead.Count >= 4096) topology.LookAhead.Clear();
                topology.LookAhead[key] = answer;
            }
            return answer;
        }

        public static bool HasCompleteCorridor(IPathfindingMgr nav, Zone zone, Vector3 start, Vector3 end,
            [CallerMemberName] string caller = null)
        {
            string previous = NavQueryProfile.Enter(caller);
            try { return HasCompleteCorridor(nav, zone, start, end, false); }
            finally { NavQueryProfile.Leave(previous); }
        }

        /// <param name="roads">True: when Detour alone fails, also try the zone road graph. Only the zone itinerary's
        /// listed seam crossings ask for it. Everywhere else (service NPCs, camps, unlisted border samples) a failed
        /// direct check is usually a truly unreachable point, the most expensive query there is, and a road search
        /// after it doubled the cost of those AI turns in the 2026-10-13 smoke run. The bot mover uses the roads
        /// on its own when a path stops far short (Pathfinder).</param>
        public static bool HasCompleteCorridor(IPathfindingMgr nav, Zone zone, Vector3 start, Vector3 end, bool roads)
        {
            // DF's stacked floors can yield DT_PARTIAL_RESULT with a fake
            // numerical endpoint after a multi-thousand-unit Z leap.  Its
            // route checks must use the strict complete 3-D validator; other
            // dungeons retain the existing bounded partial continuation.
            if (zone?.ZoneRegion?.ID == AutonomousDarknessFallsPolicy.RegionId)
                return AutonomousDarknessFallsNavigation.HasStrictSegment(nav, zone, start, end);
            // Opt-in memoization/yielding for keep planning ONLY. Every other
            // caller and the ordinary PvE corridor cache retain their behavior.
            if (nav is RvrPlanningNavigation work)
                return work.CompleteCorridor(zone, start, end, () => CalculateCompleteCorridor(nav, zone, start, end));
            if (nav is not LocalPathfindingMgr || zone == null)
                return CalculateCompleteCorridor(nav, zone, start, end);
            // Detour's search can stop at a dead end on a long walk that first leads away from the
            // goal; the zone road graph (proven short legs) then still finds the real route, and the
            // bot mover follows the same roads (Pathfinder).
            return HasDirectCorridor(nav, zone, start, end) || roads && AutonomousZoneRoads.TryRoute(nav, zone, start, end, out _);
        }

        /// <summary>The corridor check through Detour alone (no zone roads); the road graph's own legs use it.</summary>
        public static bool HasDirectCorridor(IPathfindingMgr nav, Zone zone, Vector3 start, Vector3 end)
        {
            // Only the installed provider supplies door/mesh revision tracking.
            // No quantization: even a one-unit position change gets a real query.
            if (nav is not LocalPathfindingMgr || zone == null)
                return CalculateCompleteCorridor(nav, zone, start, end);
            long revision = NavigationGeometryRevision.Read(zone);
            var key = new AutonomousCorridorCache.Key(start, end, revision);
            var cache = AutonomousCorridorCache.For(zone);
            if (cache.TryGet(key, out bool answer)) return answer;
            answer = CalculateCompleteCorridor(nav, zone, start, end);
            if (NavigationGeometryRevision.Read(zone) == revision) cache.Store(key, answer);
            return answer;
        }

        private static bool CalculateCompleteCorridor(IPathfindingMgr nav, Zone zone, Vector3 start, Vector3 end)
        {
            long profiled = NavQueryProfile.Start();
            try { return CalculateCompleteCorridorCore(nav, zone, start, end, out _); }
            finally { NavQueryProfile.Stop(NavQueryProfile.Kind.Corridor, profiled); }
        }

        /// <summary>
        /// Tool (zone road weights): how far a bot walks along the corridor <see cref="HasDirectCorridor"/> proves,
        /// segment by segment as that check walks it; NaN when there is no corridor. Not cached.
        /// </summary>
        public static float CorridorLength(IPathfindingMgr nav, Zone zone, Vector3 start, Vector3 end) =>
            CalculateCompleteCorridorCore(nav, zone, start, end, out float length) ? length : float.NaN;

        private static bool CalculateCompleteCorridorCore(IPathfindingMgr nav, Zone zone, Vector3 start, Vector3 end, out float length)
        {
            length = 0;
            WrappedPathfindingNode[] nodes = ArrayPool<WrappedPathfindingNode>.Shared.Rent(512);
            try
            {
                Span<Vector3> visited = stackalloc Vector3[17];
                visited[0] = start;
                int visitedCount = 1;
                for (int segment = 0; segment < 16; segment++)
                {
                    PathfindingResult result = nav.GetPathStraight(zone, start, end, nav.DefaultFilters, nodes);
                    if (result.NodeCount < 1 || result.NodeCount > nodes.Length) return false;
                    Vector3 last = nodes[result.NodeCount - 1].Position;
                    Vector3 walked = start;
                    for (int i = 0; i < result.NodeCount; i++)
                    {
                        length += Vector3.Distance(walked, nodes[i].Position);
                        walked = nodes[i].Position;
                    }
                    // Detour can report a partial path when the endpoint is on
                    // the final polygon edge.  A near-end partial is already a
                    // complete usable corridor; requiring 240 units of travel
                    // here incorrectly rejected short gate/seam approaches.
                    if ((result.Status == PathfindingStatus.PathFound ||
                         result.Status == PathfindingStatus.PartialPathFound) &&
                        Vector3.DistanceSquared(last, end) <= 48 * 48)
                        return result.Status == PathfindingStatus.PathFound || NearEndReachable(nav, zone, last, end);
                    // A verified winding corridor may briefly move away from
                    // its goal or finish a short segment. Detect actual stalls
                    // and cycles instead of imposing straight-line progress.
                    if (result.Status != PathfindingStatus.PartialPathFound) return false;
                    for (int i = 0; i < visitedCount; i++)
                        if (Vector3.DistanceSquared(visited[i], last) < 1) return false;
                    visited[visitedCount++] = last;
                    start = last;
                }
                return false;
            }
            finally { ArrayPool<WrappedPathfindingNode>.Shared.Return(nodes); }
        }

        /// <summary>
        /// A partial path that stops within 48 units of its end counts as complete only when nothing but open floor
        /// lies between: Vindsaul Faste's ground on the Yggdra Forest seam is a strip 48 units wide along a tower wall,
        /// and a crossing point snapped 15-35 units past the wall (inside the sealed tower room) passed as
        /// reachable. Bots walked into the wall there and gave up 74 times in one evening (2026-10-17).
        /// </summary>
        private static bool NearEndReachable(IPathfindingMgr nav, Zone zone, Vector3 last, Vector3 end)
        {
            const float Reached = 8;
            if (Vector2.DistanceSquared(new(last.X, last.Y), new(end.X, end.Y)) <= Reached * Reached) return true;
            Vector3? moved = nav.GetMoveAlongSurface(zone, last, end, nav.DefaultFilters);
            return moved == null || Vector2.DistanceSquared(new(moved.Value.X, moved.Value.Y), new(end.X, end.Y)) <= Reached * Reached;
        }

        private static bool Contains(Zone zone, Vector3 p)
        {
            return p.X >= zone.XOffset && p.X < zone.XOffset + zone.Width &&
                p.Y >= zone.YOffset && p.Y < zone.YOffset + zone.Height;
        }
    }
}
