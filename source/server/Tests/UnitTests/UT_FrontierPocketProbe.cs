using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Tool: checks whether the Midgard arrival point in Hadrian's Wall (zone 15, region 1, 654013,294113,4879) is joined to the
    /// rest of the zone's navmesh, with the real Detour library. Routes from that point, and from a grid of points around it,
    /// to Caer Benowyc and to a few frontier points. Read only.
    /// Env: OFFLINE_DAOC_NAV_ROOT (folder with navmesh/zone015.nav and lib/Detour.dll), OFFLINE_DAOC_PROOF_OUT (report file).
    /// </summary>
    [TestFixture, Explicit("Frontier pocket probe tool"), NonParallelizable]
    public class UT_FrontierPocketProbe
    {
        [Test]
        public void ProbeHadrianPad()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
            Assume.That(root != null && output != null);
            string previous = Environment.CurrentDirectory;
            Environment.CurrentDirectory = root;
            var nav = PathfindingProvider.LocalPathfindingMgr;
            var lines = new List<string>();
            try
            {
                var zone = new Zone(null, 15, "Hadrian's Wall", 73 * 8192, 35 * 8192, 65536, 65536, 15, false, 0, false, 0, 0, 0, 0, 0);
                LocalPathfindingMgr.LoadNavMesh(zone);
                try
                {
                    var nodes = new WrappedPathfindingNode[512];
                    bool Reach(Vector3 a, Vector3 b)
                    {
                        for (int segment = 0; segment < 40; segment++)
                        {
                            var res = nav.GetPathStraight(zone, a, b, nav.DefaultFilters, nodes);
                            if (res.NodeCount < 1) return false;
                            Vector3 last = nodes[res.NodeCount - 1].Position;
                            if (Vector3.Distance(last, b) <= 48) return true;
                            if (res.Status != PathfindingStatus.PartialPathFound || Vector3.Distance(last, a) < 1) return false;
                            a = last;
                        }
                        return false;
                    }

                    Vector3? Snap(Vector3 p) => nav.GetClosestPoint(zone, p, 256, 256, 800, nav.DefaultFilters);

                    var pad = new Vector3(654013, 294113, 4879);
                    var targets = new (string Name, Vector3 Point)[]
                    {
                        ("Caer Benowyc", new(653430, 345890, 6280)),
                        ("escape point", new(655200, 293217, 4879)),
                        ("Caer Erasleigh", new(621137, 370619, 6136)),
                        ("north 20000", new(654013, 314113, 4879)),
                        ("west 20000", new(634013, 294113, 4879)),
                    };

                    Vector3? padFloor = Snap(pad);
                    lines.Add($"pad {pad.X:0},{pad.Y:0},{pad.Z:0}: nearest floor {(padFloor.HasValue ? $"{padFloor.Value.X:0},{padFloor.Value.Y:0},{padFloor.Value.Z:0}" : "none")}");
                    foreach (var t in targets)
                    {
                        Vector3? floor = Snap(t.Point);
                        if (!floor.HasValue || !padFloor.HasValue) { lines.Add($"  to {t.Name}: no floor"); continue; }
                        lines.Add($"  to {t.Name} ({floor.Value.X:0},{floor.Value.Y:0},{floor.Value.Z:0}): there {Reach(padFloor.Value, floor.Value)}, back {Reach(floor.Value, padFloor.Value)}");
                    }

                    // The game's own approach resolver, from the pad and from the escape point, with no friendly doors.
                    var planning = new AutonomousKeepApproachNavigation(nav, []);
                    foreach (var origin in new[] { pad, new Vector3(655200, 293217, 4879), new Vector3(653388, 295092, 4569) })
                    {
                        bool resolved = AutonomousRvrApproach.TryResolve(planning, zone, origin, new Vector3(653430, 345890, 6280), out Vector3 approach);
                        lines.Add($"TryResolve from {origin.X:0},{origin.Y:0},{origin.Z:0} to Caer Benowyc: {resolved}" +
                                  (resolved ? $" approach {approach.X:0},{approach.Y:0},{approach.Z:0}" : ""));
                        Vector3? floor = Snap(origin);
                        if (floor.HasValue && resolved)
                            lines.Add($"   corridor {AutonomousZoneItinerary.HasCompleteCorridor(planning, zone, floor.Value, approach)} length {AutonomousZoneItinerary.CorridorLength(planning, zone, floor.Value, approach):0}");
                    }

                    {
                        bool floorOk = AutonomousNavigationSurface.TryFloor(planning, zone, pad, out Vector3 startFloor);
                        lines.Add($"TryFloor(pad): {floorOk} {startFloor.X:0},{startFloor.Y:0},{startFloor.Z:0}");
                        var goal = new Vector3(653430, 344090, 6014);
                        lines.Add($"pad -> approach 653430,344090,6014: strict corridor from TryFloor point {AutonomousZoneItinerary.HasCompleteCorridor(planning, zone, startFloor, goal)}, from raw snap {AutonomousZoneItinerary.HasCompleteCorridor(planning, zone, padFloor.Value, goal)}, length {AutonomousZoneItinerary.CorridorLength(planning, zone, startFloor, goal):0}");
                        int exit = 0, noExit = 0, corridorOk = 0, corridorNo = 0;
                        var k = new Vector3(653430, 345890, 6280);
                        foreach (int radius in new[] { 1800, 2400, 3200, 1200, 800 })
                        for (int deg = 0; deg < 360; deg += 15)
                        {
                            double r = deg * Math.PI / 180;
                            Vector3? f = nav.GetClosestPoint(zone, new Vector3(k.X + (float)Math.Cos(r) * radius, k.Y + (float)Math.Sin(r) * radius, startFloor.Z), 96, 96, 4096, nav.DefaultFilters);
                            if (!f.HasValue) continue;
                            if (!AutonomousRendezvousNavigation.HasLocalExit(planning, zone, f.Value)) { noExit++; continue; }
                            exit++;
                            if (AutonomousZoneItinerary.HasCompleteCorridor(planning, zone, startFloor, f.Value)) corridorOk++; else corridorNo++;
                        }
                        lines.Add($"ring candidates: with exit {exit}, without {noExit}; corridor from the pad ok {corridorOk}, failed {corridorNo}");
                    }

                    var spots = new (string Name, ushort Zone, int OffX, int OffY, Vector3 P)[] { ("Alb200", 214, 417792, 286720, new Vector3(474679, 342496, 4080)), ("Alb100", 115, 589824, 573440, new Vector3(597274, 629875, 5971)), ("Mid1", 15, 598016, 286720, new Vector3(654013, 294113, 4879)), ("Mid200", 214, 417792, 286720, new Vector3(473000, 296290, 3871)), ("Hib1", 15, 598016, 286720, new Vector3(606664, 295125, 4839)), ("Hib100", 115, 589824, 573440, new Vector3(596891, 582904, 6031)), ("Alb1", 11, 565248, 417792, new Vector3(585685, 475450, 2602)), ("Mid100", 111, 720896, 606208, new Vector3(766219, 667345, 5736)), ("Hib200", 207, 286720, 417792, new Vector3(332862, 418660, 5184)) };
                    foreach (var s in spots)
                    {
                        var sz = new Zone(null, s.Zone, s.Name, s.OffX, s.OffY, 65536, 65536, s.Zone, false, 0, false, 0, 0, 0, 0, 0);
                        LocalPathfindingMgr.LoadNavMesh(sz);
                        try
                        {
                            bool spotOk = AutonomousNavigationSurface.TryFloor(planning, sz, s.P, out _);
                            Vector3? f = nav.GetClosestPoint(sz, s.P, 2, 2, 128, nav.DefaultFilters);
                            Vector3? wide = nav.GetClosestPoint(sz, s.P, 64, 64, 400, nav.DefaultFilters);
                            lines.Add($"SPOT {s.Name} zone {s.Zone} {s.P.X:0},{s.P.Y:0},{s.P.Z:0}: TryFloor {spotOk}, floor {(f.HasValue ? $"{f.Value.Z:0}" : "none")} (spot Z minus floor {(f.HasValue ? s.P.Z - f.Value.Z : float.NaN):0}), nearest wide {(wide.HasValue ? $"{wide.Value.X:0},{wide.Value.Y:0},{wide.Value.Z:0}" : "none")}");
                        }
                        finally { LocalPathfindingMgr.UnloadNavMesh(sz); }
                    }

                    // A grid around the pad: which points join Caer Benowyc, and which do not.
                    Vector3? keep = Snap(targets[0].Point);
                    int ok = 0, bad = 0, none = 0;
                    var badPoints = new List<string>();
                    for (int dx = -2400; dx <= 2400; dx += 300)
                    for (int dy = -2400; dy <= 2400; dy += 300)
                    {
                        Vector3? start = Snap(pad + new Vector3(dx, dy, 0));
                        if (!start.HasValue || Vector2.Distance(new(start.Value.X, start.Value.Y), new(pad.X + dx, pad.Y + dy)) > 200) { none++; continue; }
                        if (keep.HasValue && Reach(start.Value, keep.Value)) ok++;
                        else { bad++; badPoints.Add($"{start.Value.X:0},{start.Value.Y:0},{start.Value.Z:0}"); }
                    }
                    lines.Add($"grid +-2400 step 300 around the pad: {ok} points reach Caer Benowyc, {bad} do not, {none} have no floor");
                    foreach (string p in badPoints.Take(20)) lines.Add("    NO " + p);
                }
                finally { LocalPathfindingMgr.UnloadNavMesh(zone); }
            }
            finally { Environment.CurrentDirectory = previous; }
            File.WriteAllLines(output, lines);
            foreach (string l in lines) TestContext.Progress.WriteLine(l);
        }

        [Test]
        public void ProbeEmainMidgardMarch()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
            Assume.That(root != null && output != null);
            string previous = Environment.CurrentDirectory;
            Environment.CurrentDirectory = root;
            var nav = PathfindingProvider.LocalPathfindingMgr;
            var lines = new List<string>();
            try
            {
                var zone = new Zone(null, 214, "Emain Macha", 51 * 8192, 35 * 8192, 65536, 65536, 214, false, 0, false, 0, 0, 0, 0, 0);
                LocalPathfindingMgr.LoadNavMesh(zone);
                try
                {
                    var planning = new AutonomousKeepApproachNavigation(nav, []);
                    var keep = new Vector3(437607, 368014, 4088);
                    var origins = new (string Name, Vector3 P)[]
                    {
                        ("Midgard gate fan point", new(474107, 295199, 3871)),
                        ("Midgard gate spot", new(473000, 296290, 3871)),
                        ("stuck 1", new(438194, 340353, 2492)),
                        ("stuck 2", new(435584, 342963, 2722)),
                        ("stuck 3", new(431126, 352197, 2799)),
                        ("Dun Crauchon area", new(425877, 318720, 4776)),
                    };
                    foreach (var o in origins)
                    {
                        bool floor = AutonomousNavigationSurface.TryFloor(planning, zone, o.P, out Vector3 start);
                        Vector3? snap = nav.GetClosestPoint(zone, o.P, 2, 2, 128, nav.DefaultFilters);
                        bool resolved = AutonomousRvrApproach.TryResolve(planning, zone, o.P, keep, out Vector3 approach);
                        string corridor = "";
                        if (floor)
                        {
                            Vector3? kf = nav.GetClosestPoint(zone, keep, 96, 96, 4096, nav.DefaultFilters);
                            if (kf.HasValue) corridor = $", direct corridor to keep floor {AutonomousZoneItinerary.HasCompleteCorridor(planning, zone, start, kf.Value)}";
                        }
                        foreach (int radius in new[] { 800, 1200, 1800, 2400, 3200 })
                        {
                            int found = 0, exit = 0, ok = 0, far = 0;
                            for (int deg = 0; deg < 360; deg += 15)
                            {
                                double r = deg * Math.PI / 180;
                                Vector3? f = nav.GetClosestPoint(zone, new Vector3(keep.X + (float)Math.Cos(r) * radius, keep.Y + (float)Math.Sin(r) * radius, start.Z), 96, 96, 4096, nav.DefaultFilters);
                                if (!f.HasValue) continue;
                                found++;
                                float dist = Vector2.Distance(new(f.Value.X, f.Value.Y), new(keep.X, keep.Y));
                                if (dist is < 650 or > 3500) { far++; continue; }
                                if (!AutonomousRendezvousNavigation.HasLocalExit(planning, zone, f.Value)) continue;
                                exit++;
                                if (floor && AutonomousZoneItinerary.HasCompleteCorridor(planning, zone, start, f.Value)) ok++;
                            }
                            lines.Add($"   {o.Name} ring {radius}: floors {found}/24, outside 650-3500 {found - far}, with local exit {exit}, corridor ok {ok}");
                        }
                        lines.Add($"{o.Name} {o.P.X:0},{o.P.Y:0},{o.P.Z:0}: TryFloor {floor} (floor {(snap.HasValue ? $"{snap.Value.Z:0}" : "none")}), TryResolve to Dun Crimthain {resolved}{(resolved ? $" approach {approach.X:0},{approach.Y:0},{approach.Z:0}" : "")}{corridor}");
                    }
                }
                finally { LocalPathfindingMgr.UnloadNavMesh(zone); }
            }
            finally { Environment.CurrentDirectory = previous; }
            File.WriteAllLines(output, lines);
            foreach (string l in lines) TestContext.Progress.WriteLine(l);
        }

        [Test]
        public void ProbeSeam214To212()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
            Assume.That(root != null && output != null);
            string previous = Environment.CurrentDirectory;
            Environment.CurrentDirectory = root;
            var nav = PathfindingProvider.LocalPathfindingMgr;
            var lines = new List<string>();
            try
            {
                var z214 = new Zone(null, 214, "Emain Macha", 51 * 8192, 35 * 8192, 65536, 65536, 214, false, 0, false, 0, 0, 0, 0, 0);
                var z212 = new Zone(null, 212, "Breifine", 47 * 8192, 43 * 8192, 65536, 65536, 212, false, 0, false, 0, 0, 0, 0, 0);
                LocalPathfindingMgr.LoadNavMesh(z214);
                LocalPathfindingMgr.LoadNavMesh(z212);
                try
                {
                    var nodes = new WrappedPathfindingNode[512];
                    bool Reach(Zone zone, Vector3 a, Vector3 b)
                    {
                        for (int segment = 0; segment < 40; segment++)
                        {
                            var res = nav.GetPathStraight(zone, a, b, nav.DefaultFilters, nodes);
                            if (res.NodeCount < 1) return false;
                            Vector3 last = nodes[res.NodeCount - 1].Position;
                            if (Vector3.Distance(last, b) <= 48) return true;
                            if (res.Status != PathfindingStatus.PartialPathFound || Vector3.Distance(last, a) < 1) return false;
                            a = last;
                        }
                        return false;
                    }

                    // Anchors: where the marching bots stall (214) and the keep (212).
                    Vector3? stall = nav.GetClosestPoint(z214, new Vector3(431126, 352197, 2799), 64, 64, 400, nav.DefaultFilters);
                    Vector3? keep = nav.GetClosestPoint(z212, new Vector3(437607, 368014, 4088), 400, 400, 4096, nav.DefaultFilters);
                    Vector3? gate = nav.GetClosestPoint(z214, new Vector3(474107, 295199, 3871), 64, 64, 400, nav.DefaultFilters);
                    lines.Add($"stall floor {stall}, keep floor {keep}, gate floor {gate}");
                    lines.Add("zone 214 edge y=352256, zone 212 starts y=352256, 212 x range 385024-450560, 214 x range 417792-483328");
                    int pairs = 0, fromStall = 0, fromGate = 0, toKeep = 0, both = 0;
                    var good = new List<string>();
                    var zs = new List<(int X, float Z, bool S, bool G)>();
                    for (int x = 417792; x < 450560; x += 128)
                    {
                        float edge = 352256;
                        Vector3? inside = nav.GetClosestPoint(z214, new Vector3(x, edge - 48, 3000), 24, 24, 6000, nav.DefaultFilters);
                        Vector3? outside = nav.GetClosestPoint(z212, new Vector3(x, edge + 48, 3000), 24, 24, 6000, nav.DefaultFilters);
                        if (!inside.HasValue || !outside.HasValue) continue;
                        if (Math.Abs(inside.Value.Z - outside.Value.Z) > 64) continue;
                        pairs++;
                        if (x >= 430000 && x <= 432500) lines.Add($"  detail x={x} inside {inside.Value.X:0},{inside.Value.Y:0},{inside.Value.Z:0} outside {outside.Value.X:0},{outside.Value.Y:0},{outside.Value.Z:0}");
                        bool s = stall.HasValue && Reach(z214, stall.Value, inside.Value);
                        bool g = gate.HasValue && Reach(z214, gate.Value, inside.Value);
                        bool k = keep.HasValue && Reach(z212, outside.Value, keep.Value);
                        if (s) fromStall++;
                        if (g) fromGate++;
                        if (k) toKeep++;
                        if ((s || g) && k) { both++; zs.Add((x, inside.Value.Z, s, g)); if (good.Count < 0) good.Add($"x={x} inside {inside.Value.Z:0} outside {outside.Value.Z:0} stall={s} gate={g}"); }
                    }
                    lines.Add($"border pairs with matching floor: {pairs}; reachable from the stall point {fromStall}, from the gate {fromGate}; outside point reaches the keep {toKeep}; usable crossings {both}");
                    {
                        var planning = new AutonomousKeepApproachNavigation(nav, []);
                        var keepPoint = new Vector3(437607, 368014, 4088);
                        var across = new Vector3(431104, 352304, 2794);
                        bool resolved = AutonomousRvrApproach.TryResolve(planning, z212, across, keepPoint, out Vector3 approach);
                        lines.Add($"TryResolve inside zone 212 from the crossing {across.X:0},{across.Y:0},{across.Z:0} to Dun Crimthain: {resolved}{(resolved ? $" approach {approach.X:0},{approach.Y:0},{approach.Z:0}" : "")}");
                        bool hasStart = AutonomousNavigationSurface.TryFloor(planning, z212, across, out Vector3 start);
                        foreach (int radius in new[] { 800, 1200, 1800, 2400, 3200 })
                        {
                            int found = 0, exit = 0, ok = 0;
                            for (int deg = 0; deg < 360; deg += 15)
                            {
                                double r = deg * Math.PI / 180;
                                Vector3? f = nav.GetClosestPoint(z212, new Vector3(keepPoint.X + (float)Math.Cos(r) * radius, keepPoint.Y + (float)Math.Sin(r) * radius, start.Z), 96, 96, 4096, nav.DefaultFilters);
                                if (!f.HasValue) continue;
                                found++;
                                if (!AutonomousRendezvousNavigation.HasLocalExit(planning, z212, f.Value)) continue;
                                exit++;
                                if (hasStart && AutonomousZoneItinerary.HasCompleteCorridor(planning, z212, start, f.Value)) ok++;
                            }
                            lines.Add($"   zone 212 ring {radius}: floors {found}/24, with local exit {exit}, strict corridor from the crossing ok {ok}");
                        }
                    }
                    {
                        var from = new Vector3(432480, 352320, 2794);
                        var waypoint = new Vector3(432856, 359486, 2307);
                        Vector3? fromFloor = nav.GetClosestPoint(z212, from, 64, 64, 400, nav.DefaultFilters);
                        Vector3? wpFloor = nav.GetClosestPoint(z212, waypoint, 64, 64, 400, nav.DefaultFilters);
                        Vector3? wpWide = nav.GetClosestPoint(z212, waypoint, 400, 400, 4096, nav.DefaultFilters);
                        lines.Add($"waypoint 432856,359486,2307 in zone 212: floor near {(wpFloor.HasValue ? $"{wpFloor.Value.X:0},{wpFloor.Value.Y:0},{wpFloor.Value.Z:0}" : "none")}, floor wide {(wpWide.HasValue ? $"{wpWide.Value.X:0},{wpWide.Value.Y:0},{wpWide.Value.Z:0}" : "none")}");
                        if (fromFloor.HasValue && wpFloor.HasValue)
                            lines.Add($"  crossing floor {fromFloor.Value.X:0},{fromFloor.Value.Y:0},{fromFloor.Value.Z:0} -> waypoint: there {Reach(z212, fromFloor.Value, wpFloor.Value)}, back {Reach(z212, wpFloor.Value, fromFloor.Value)}");
                        if (fromFloor.HasValue && wpWide.HasValue)
                            lines.Add($"  crossing floor -> wide floor: there {Reach(z212, fromFloor.Value, wpWide.Value)}");
                    }
                    foreach (string g in good) lines.Add("  " + g);
                    foreach (var band in new[] { (0, 3500), (3500, 4500), (4500, 5500), (5500, 6500), (6500, 8000) })
                    {
                        var inBand = zs.Where(c => c.Z >= band.Item1 && c.Z < band.Item2).ToList();
                        lines.Add($"  crossings with Z {band.Item1}-{band.Item2}: {inBand.Count} (from stall {inBand.Count(c => c.S)}, from gate {inBand.Count(c => c.G)})" +
                                  (inBand.Count > 0 ? $", x {inBand.Min(c => c.X)}-{inBand.Max(c => c.X)}" : ""));
                    }
                }
                finally { LocalPathfindingMgr.UnloadNavMesh(z214); LocalPathfindingMgr.UnloadNavMesh(z212); }
            }
            finally { Environment.CurrentDirectory = previous; }
            File.WriteAllLines(output, lines);
            foreach (string l in lines) TestContext.Progress.WriteLine(l);
        }

        [Test]
        public void ProbeSeam211To207()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
            Assume.That(root != null && output != null);
            string previous = Environment.CurrentDirectory;
            Environment.CurrentDirectory = root;
            var nav = PathfindingProvider.LocalPathfindingMgr;
            var lines = new List<string>();
            try
            {
                // 211 Cruachan Gorge and 207 Connacht: 211 offset (OffX, OffY) and 207 lie one above the other at y = 417792.
                var za = new Zone(null, 211, "Cruachan Gorge", 0, 0, 65536, 65536, 211, false, 0, false, 0, 0, 0, 0, 0);
                var zb = new Zone(null, 207, "Connacht", 0, 0, 65536, 65536, 207, false, 0, false, 0, 0, 0, 0, 0);
                string dbPath = Environment.GetEnvironmentVariable("OFFLINE_DAOC_DB_PATH");
                int offAx = 0, offAy = 0, offBx = 0, offBy = 0;
                using (var db = new System.Data.SQLite.SQLiteConnection($"Data Source={dbPath};Read Only=True;Pooling=False;"))
                {
                    db.Open();
                    using var q = db.CreateCommand();
                    q.CommandText = "select ZoneID,OffsetX,OffsetY from Zones where ZoneID in (211,207)";
                    using var r = q.ExecuteReader();
                    while (r.Read())
                    {
                        if (r.GetInt32(0) == 211) { offAx = r.GetInt32(1) * 8192; offAy = r.GetInt32(2) * 8192; }
                        else { offBx = r.GetInt32(1) * 8192; offBy = r.GetInt32(2) * 8192; }
                    }
                }
                za = new Zone(null, 211, "Cruachan Gorge", offAx, offAy, 65536, 65536, 211, false, 0, false, 0, 0, 0, 0, 0);
                zb = new Zone(null, 207, "Connacht", offBx, offBy, 65536, 65536, 207, false, 0, false, 0, 0, 0, 0, 0);
                lines.Add($"211 offset {offAx},{offAy}; 207 offset {offBx},{offBy}");
                LocalPathfindingMgr.LoadNavMesh(za);
                LocalPathfindingMgr.LoadNavMesh(zb);
                try
                {
                    var nodes = new WrappedPathfindingNode[512];
                    bool Reach(Zone zone, Vector3 a, Vector3 b)
                    {
                        for (int segment = 0; segment < 40; segment++)
                        {
                            var res = nav.GetPathStraight(zone, a, b, nav.DefaultFilters, nodes);
                            if (res.NodeCount < 1) return false;
                            Vector3 last = nodes[res.NodeCount - 1].Position;
                            if (Vector3.Distance(last, b) <= 48) return true;
                            if (res.Status != PathfindingStatus.PartialPathFound || Vector3.Distance(last, a) < 1) return false;
                            a = last;
                        }
                        return false;
                    }

                    var leader = new Vector3(334880, 417728, 6528);
                    var member = new Vector3(334650, 418030, 5850);
                    Zone ZoneOf(Vector3 p) => p.Y < 417792 ? za : zb;
                    Vector3? leaderFloor = nav.GetClosestPoint(za, leader, 64, 64, 600, nav.DefaultFilters);
                    Vector3? memberFloor = nav.GetClosestPoint(zb, member, 64, 64, 600, nav.DefaultFilters);
                    lines.Add($"leader {leader} floor {leaderFloor}; member {member} floor {memberFloor}");
                    lines.Add($"TryFloor leader {AutonomousNavigationSurface.TryFloor(nav, za, leader, out _)}, member {AutonomousNavigationSurface.TryFloor(nav, zb, member, out _)}");

                    // The border at y = 417792: every 64 units along x, a point on each side.
                    int pairs = 0, fromLeader = 0, fromMember = 0, usable = 0;
                    var usableList = new List<string>();
                    float edge = 417792;
                    for (int x = (int)Math.Max(offAx, offBx); x < Math.Min(offAx, offBx) + 65536; x += 64)
                    {
                        Vector3? inside = nav.GetClosestPoint(za, new Vector3(x, edge - 48, 6000), 24, 24, 8000, nav.DefaultFilters);
                        Vector3? outside = nav.GetClosestPoint(zb, new Vector3(x, edge + 48, 6000), 24, 24, 8000, nav.DefaultFilters);
                        if (!inside.HasValue || !outside.HasValue || Math.Abs(inside.Value.Z - outside.Value.Z) > 64) continue;
                        pairs++;
                        bool l = leaderFloor.HasValue && Reach(za, leaderFloor.Value, inside.Value);
                        bool m = memberFloor.HasValue && Reach(zb, memberFloor.Value, outside.Value);
                        if (x >= 334500 && x <= 335300)
                            lines.Add($"  detail x={x} inside {inside.Value.X:0},{inside.Value.Y:0},{inside.Value.Z:0} outside {outside.Value.Z:0}: leader reaches inside {l}, member reaches outside {m}");
                        if (l) fromLeader++;
                        if (m) fromMember++;
                        if (l && m) { usable++; if (usableList.Count < 40) usableList.Add($"x={x} Z {inside.Value.Z:0}/{outside.Value.Z:0}"); }
                    }
                    lines.Add($"border pairs (matching floor) {pairs}; reachable from the leader (211 side) {fromLeader}; from the member (207 side) {fromMember}; usable by both {usable}");
                    foreach (string u in usableList) lines.Add("  " + u);
                    // Direct: the member to the leader within each mesh (the leader sits in 211, the member in 207).
                    lines.Add($"member -> leader inside 207: {(leaderFloor.HasValue && memberFloor.HasValue ? Reach(zb, memberFloor.Value, new Vector3(leaderFloor.Value.X, edge + 48, leaderFloor.Value.Z)) : false)}");
                }
                finally { LocalPathfindingMgr.UnloadNavMesh(za); LocalPathfindingMgr.UnloadNavMesh(zb); }
            }
            finally { Environment.CurrentDirectory = previous; }
            File.WriteAllLines(output, lines);
            foreach (string l in lines) TestContext.Progress.WriteLine(l);
        }

        /// <summary>
        /// Tool: where two stragglers (Oseisred, Osenalwell) ended after being put on the Castle Sauvage rendezvous (zone 11):
        /// floor under each point and reachability to and from the rendezvous. Read only.
        /// </summary>
        [Test]
        public void ProbeStragglerSpots()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
            Assume.That(root != null && output != null);
            string previous = Environment.CurrentDirectory;
            Environment.CurrentDirectory = root;
            var nav = PathfindingProvider.LocalPathfindingMgr;
            var lines = new List<string>();
            var zone = new Zone(null, 11, "Castle Sauvage", 565248, 417792, 65536, 65536, 11, false, 0, false, 0, 0, 0, 0, 0);
            LocalPathfindingMgr.LoadNavMesh(zone);
            try
            {
                var nodes = new WrappedPathfindingNode[512];
                bool Reach(Vector3 a, Vector3 b)
                {
                    for (int segment = 0; segment < 40; segment++)
                    {
                        var res = nav.GetPathStraight(zone, a, b, nav.DefaultFilters, nodes);
                        if (res.NodeCount < 1) return false;
                        Vector3 last = nodes[res.NodeCount - 1].Position;
                        if (Vector3.Distance(last, b) <= 48) return true;
                        if (res.Status != PathfindingStatus.PartialPathFound || Vector3.Distance(last, a) < 1) return false;
                        a = last;
                    }
                    return false;
                }
                string F(Vector3? v) => v.HasValue ? $"{v.Value.X:0},{v.Value.Y:0},{v.Value.Z:0}" : "none";
                Vector3? Snap(Vector3 p) => nav.GetClosestPoint(zone, p, 64, 64, 400, nav.DefaultFilters);
                var spots = new (string Name, Vector3 Point)[]
                {
                    ("rendezvous", new(586044, 477221, 2624)),
                    ("Oseisred", new(587416, 474710, 2651)),
                    ("Osenalwell", new(586702, 473844, 2721)),
                    ("keep pad", new(585937, 474850, 2718)),
                    ("keep login", new(586100, 475392, 2653)),
                    ("gate", new(585685, 475450, 2602)),
                    ("Leofenenwin", new(586058, 477336, 2624)),
                };
                var floors = spots.Select(s => (s.Name, Floor: Snap(s.Point))).ToArray();
                foreach (var a in floors)
                    lines.Add($"{a.Name}: floor {F(a.Floor)}");
                foreach (var a in floors)
                foreach (var b in floors)
                {
                    if (a.Name == b.Name || !a.Floor.HasValue || !b.Floor.HasValue) continue;
                    lines.Add($"   {a.Name} -> {b.Name}: {Reach(a.Floor.Value, b.Floor.Value)}");
                }
            }
            finally { LocalPathfindingMgr.UnloadNavMesh(zone); Environment.CurrentDirectory = previous; }
            File.WriteAllLines(output, lines);
            foreach (string l in lines) TestContext.Progress.WriteLine(l);
        }

        /// <summary>
        /// Tool: the three zone seams where the 2026-11-07 overnight run saw bots turn back (zone seam cycle): 0|11 in region 1,
        /// 100|111 in region 100, 200|206 in region 200. For each seam, the crossings along the border are grouped by what
        /// connects them on each side (real Detour); the report shows the groups, the crossings that join the largest group of
        /// both sides, and the stuck point. Read only.
        /// </summary>
        [Test]
        public void ProbeSeamCycles()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
            Assume.That(root != null && output != null);
            string previous = Environment.CurrentDirectory;
            Environment.CurrentDirectory = root;
            var nav = PathfindingProvider.LocalPathfindingMgr;
            var lines = new List<string>();
            try
            {
                var cases = new (string Label, (int Id, string Name, int X, int Y) In, (int Id, string Name, int X, int Y) Out, bool Horizontal, int Border, int Sign, int Stuck, int From, int To)[]
                {
                    ("region 1: Camelot Hills (0) to Forest Sauvage (11)", (0, "Camelot Hills", 67, 59), (11, "Forest Sauvage", 69, 51), true, 483328, 1, 586528, 565248, 614400),
                    ("region 100: Vale of Mularn (100) to Uppland (111)", (100, "Vale of Mularn", 92, 82), (111, "Uppland", 88, 74), true, 671744, 1, 763680, 753664, 786432),
                    ("region 200: Lough Derg (200) to Valley of Bri Leith (206)", (200, "Lough Derg", 39, 59), (206, "Valley of Bri Leith", 47, 59), false, 385024, -1, 486688, 483328, 495000),
                };
                foreach (var c in cases)
                {
                    var zin = new Zone(null, (ushort)c.In.Id, c.In.Name, c.In.X * 8192, c.In.Y * 8192, 65536, 65536, (ushort)c.In.Id, false, 0, false, 0, 0, 0, 0, 0);
                    var zout = new Zone(null, (ushort)c.Out.Id, c.Out.Name, c.Out.X * 8192, c.Out.Y * 8192, 65536, 65536, (ushort)c.Out.Id, false, 0, false, 0, 0, 0, 0, 0);
                    LocalPathfindingMgr.LoadNavMesh(zin);
                    LocalPathfindingMgr.LoadNavMesh(zout);
                    try
                    {
                        var nodes = new WrappedPathfindingNode[512];
                        bool Reach(Zone zone, Vector3 a, Vector3 b)
                        {
                            for (int segment = 0; segment < 40; segment++)
                            {
                                var res = nav.GetPathStraight(zone, a, b, nav.DefaultFilters, nodes);
                                if (res.NodeCount < 1) return false;
                                Vector3 last = nodes[res.NodeCount - 1].Position;
                                if (Vector3.Distance(last, b) <= 48) return true;
                                if (res.Status != PathfindingStatus.PartialPathFound || Vector3.Distance(last, a) < 1) return false;
                                a = last;
                            }
                            return false;
                        }

                        lines.Add("== " + c.Label);
                        var samples = new List<(int Along, Vector3 In, Vector3 Out)>();
                        for (int along = c.From; along < c.To; along += 128)
                        {
                            Vector3 ProbePoint(int offset) => c.Horizontal
                                ? new Vector3(along, c.Border + offset, 3000)
                                : new Vector3(c.Border + offset, along, 3000);
                            Vector3? inside = nav.GetClosestPoint(zin, ProbePoint(c.Sign * 48), 24, 24, 9000, nav.DefaultFilters);
                            Vector3? outside = nav.GetClosestPoint(zout, ProbePoint(-c.Sign * 48), 24, 24, 9000, nav.DefaultFilters);
                            if (inside.HasValue && outside.HasValue) samples.Add((along, inside.Value, outside.Value));
                        }

                        List<int> Group(Func<(int Along, Vector3 In, Vector3 Out), Vector3> pick, Zone zone, out List<int> sizes)
                        {
                            var reps = new List<Vector3>();
                            var ids = new List<int>();
                            sizes = new List<int>();
                            foreach (var s in samples)
                            {
                                Vector3 point = pick(s);
                                int found = -1;
                                for (int i = 0; i < reps.Count && found < 0; i++)
                                    if (Reach(zone, point, reps[i])) found = i;
                                if (found < 0) { reps.Add(point); sizes.Add(0); found = reps.Count - 1; }
                                sizes[found]++;
                                ids.Add(found);
                            }
                            return ids;
                        }

                        var inGroups = Group(s => s.In, zin, out var inSizes);
                        var outGroups = Group(s => s.Out, zout, out var outSizes);
                        lines.Add($"   crossings with floor on both sides: {samples.Count}; inside groups (sizes) {string.Join(",", inSizes)}; outside groups (sizes) {string.Join(",", outSizes)}");
                        int bigIn = inSizes.IndexOf(inSizes.Max()), bigOut = outSizes.IndexOf(outSizes.Max());
                        int good = 0, goodWalk = 0;
                        for (int i = 0; i < samples.Count; i++)
                        {
                            var s = samples[i];
                            float dz = Math.Abs(s.In.Z - s.Out.Z);
                            bool main = inGroups[i] == bigIn && outGroups[i] == bigOut;
                            if (main) good++;
                            if (main && dz <= 64) goodWalk++;
                            bool nearStuck = Math.Abs(s.Along - c.Stuck) <= 400;
                            if (nearStuck || (main && dz <= 64 && goodWalk <= 12))
                                lines.Add($"   along={s.Along} in z={s.In.Z:0} (group {inGroups[i]}) out z={s.Out.Z:0} (group {outGroups[i]}) dz={dz:0} main-main={main}{(nearStuck ? "  <- near the stuck point" : "")}");
                        }
                        lines.Add($"   crossings joining the largest group of both sides: {good}; of those with a step of at most 64 units: {goodWalk}");
                        if (good > 0)
                        {
                            var mains = Enumerable.Range(0, samples.Count).Where(i => inGroups[i] == bigIn && outGroups[i] == bigOut).Select(i => samples[i].Along).ToList();
                            lines.Add($"   main-main crossings run from {mains.Min()} to {mains.Max()}; nearest to the stuck point {c.Stuck}: {mains.OrderBy(a => Math.Abs(a - c.Stuck)).First()}");
                        }
                    }
                    finally { LocalPathfindingMgr.UnloadNavMesh(zin); LocalPathfindingMgr.UnloadNavMesh(zout); }
                }
            }
            finally { Environment.CurrentDirectory = previous; }
            File.WriteAllLines(output, lines);
            foreach (string l in lines) TestContext.Progress.WriteLine(l);
        }

        /// <summary>
        /// Tool: the muster posts where bots fail (Castle Sauvage, zone 11; Svasud Faste side, zone 15). For each case: the bot's
        /// stuck point, the post it cannot reach and the gate spot; floor under each and reachability both ways. Read only.
        /// </summary>
        [Test]
        public void ProbeMusterPosts()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
            Assume.That(root != null && output != null);
            string previous = Environment.CurrentDirectory;
            Environment.CurrentDirectory = root;
            var nav = PathfindingProvider.LocalPathfindingMgr;
            var lines = new List<string>();
            var cases = new (string Name, ushort ZoneId, int OffX, int OffY, Vector3 Stuck, Vector3 Post, Vector3 Gate)[]
            {
                ("Albion Castle Sauvage", 11, 565248, 417792, new(583984, 478179, 2784), new(583984, 478068, 2656), new(585685, 475450, 2602)),
                ("Albion Castle Sauvage 2", 11, 565248, 417792, new(584253, 478082, 2612), new(584253, 478082, 2612), new(585685, 475450, 2602)),
                ("Midgard Hadrian", 15, 598016, 286720, new(656047, 292227, 4990), new(656121, 292140, 4851), new(654013, 294113, 4831)),
                ("Midgard Hadrian 2", 15, 598016, 286720, new(655873, 292201, 4870), new(655873, 292201, 4870), new(654013, 294113, 4831)),
            };
            try
            {
                foreach (var c in cases)
                {
                    var zone = new Zone(null, c.ZoneId, c.Name, c.OffX, c.OffY, 65536, 65536, c.ZoneId, false, 0, false, 0, 0, 0, 0, 0);
                    LocalPathfindingMgr.LoadNavMesh(zone);
                    try
                    {
                        var nodes = new WrappedPathfindingNode[512];
                        bool Reach(Vector3 a, Vector3 b)
                        {
                            for (int segment = 0; segment < 40; segment++)
                            {
                                var res = nav.GetPathStraight(zone, a, b, nav.DefaultFilters, nodes);
                                if (res.NodeCount < 1) return false;
                                Vector3 last = nodes[res.NodeCount - 1].Position;
                                if (Vector3.Distance(last, b) <= 48) return true;
                                if (res.Status != PathfindingStatus.PartialPathFound || Vector3.Distance(last, a) < 1) return false;
                                a = last;
                            }
                            return false;
                        }
                        string F(Vector3? v) => v.HasValue ? $"{v.Value.X:0},{v.Value.Y:0},{v.Value.Z:0}" : "none";
                        Vector3? Snap(Vector3 p) => nav.GetClosestPoint(zone, p, 64, 64, 400, nav.DefaultFilters);
                        Vector3? s = Snap(c.Stuck), p = Snap(c.Post), g = Snap(c.Gate);
                        lines.Add($"== {c.Name}: stuck {F(c.Stuck)} floor {F(s)}; post {F(c.Post)} floor {F(p)}; gate {F(c.Gate)} floor {F(g)}");
                        if (s.HasValue && p.HasValue) lines.Add($"   stuck->post {Reach(s.Value, p.Value)}, post->stuck {Reach(p.Value, s.Value)}");
                        if (s.HasValue && g.HasValue) lines.Add($"   stuck->gate {Reach(s.Value, g.Value)}, gate->stuck {Reach(g.Value, s.Value)}");
                        if (p.HasValue && g.HasValue) lines.Add($"   post->gate {Reach(p.Value, g.Value)}, gate->post {Reach(g.Value, p.Value)}");
                        // How the mesh around the post looks: floors at the ring, and which of them the gate reaches.
                        int ok = 0, no = 0;
                        for (int radius = 100; radius <= 1000; radius += 150)
                        for (int deg = 0; deg < 360; deg += 30)
                        {
                            double r = deg * Math.PI / 180;
                            Vector3? f = nav.GetClosestPoint(zone, new Vector3(c.Post.X + (float)Math.Cos(r) * radius, c.Post.Y + (float)Math.Sin(r) * radius, c.Post.Z), 48, 48, 200, nav.DefaultFilters);
                            if (!f.HasValue || !g.HasValue) continue;
                            if (Reach(g.Value, f.Value)) ok++; else no++;
                        }
                        lines.Add($"   floors within 1000 of the post: reachable from the gate {ok}, not reachable {no}");
                    }
                    finally { LocalPathfindingMgr.UnloadNavMesh(zone); }
                }
            }
            finally { Environment.CurrentDirectory = previous; }
            File.WriteAllLines(output, lines);
            foreach (string l in lines) TestContext.Progress.WriteLine(l);
        }

        /// <summary>
        /// Tool: can a regroup at a border keep gate build its formation slots? For each gate spot, every angle (5 degrees) of the
        /// 8-member ring (radius 88) goes through the game's own slot resolver. Read only.
        /// </summary>
        [Test]
        public void ProbeGateSlots()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
            Assume.That(root != null && output != null);
            string previous = Environment.CurrentDirectory;
            Environment.CurrentDirectory = root;
            var nav = PathfindingProvider.LocalPathfindingMgr;
            var lines = new List<string>();
            var spots = new (string Name, ushort Zone, int OffX, int OffY, Vector3 P)[]
            {
                ("Alb200", 214, 417792, 286720, new(474679, 342496, 4080)), ("Alb100", 115, 589824, 573440, new(597274, 629875, 5971)),
                ("Mid1", 15, 598016, 286720, new(654013, 294113, 4831)), ("Mid200", 214, 417792, 286720, new(473000, 296290, 3871)),
                ("Hib1", 15, 598016, 286720, new(606664, 295125, 4839)), ("Hib100", 115, 589824, 573440, new(596891, 582904, 5996)),
                ("Alb1", 11, 565248, 417792, new(585685, 475450, 2602)), ("Mid100", 111, 720896, 606208, new(766219, 667345, 5736)),
                ("Hib200", 207, 286720, 417792, new(332862, 418660, 5184)),
            };
            try
            {
                foreach (var s in spots)
                {
                    var zone = new Zone(null, s.Zone, s.Name, s.OffX, s.OffY, 65536, 65536, s.Zone, false, 0, false, 0, 0, 0, 0, 0);
                    LocalPathfindingMgr.LoadNavMesh(zone);
                    try
                    {
                        int ok = 0, bad = 0;
                        var badAngles = new List<int>();
                        for (int deg = 0; deg < 360; deg += 5)
                        {
                            double r = deg * Math.PI / 180;
                            var desired = new Vector3(s.P.X + (float)Math.Cos(r) * 88, s.P.Y + (float)Math.Sin(r) * 88, s.P.Z);
                            if (AutonomousRendezvousNavigation.TryResolveFormationSlot(nav, zone, s.P, desired, out _)) ok++;
                            else { bad++; badAngles.Add(deg); }
                        }
                        lines.Add($"{s.Name} {s.P.X:0},{s.P.Y:0},{s.P.Z:0}: ring slots ok {ok}, failing {bad}" + (bad > 0 ? $" at {string.Join(",", badAngles)}" : ""));
                    }
                    finally { LocalPathfindingMgr.UnloadNavMesh(zone); }
                }
            }
            finally { Environment.CurrentDirectory = previous; }
            File.WriteAllLines(output, lines);
            foreach (string l in lines) TestContext.Progress.WriteLine(l);
        }
    }
}
