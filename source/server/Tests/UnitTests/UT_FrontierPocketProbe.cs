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
    }
}
