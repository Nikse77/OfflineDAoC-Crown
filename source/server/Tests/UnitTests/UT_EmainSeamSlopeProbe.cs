using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Owner 2026-12-08 ("i gruppi tendono a bloccarsi sulle salite ripide"): six times today a party member stood about
/// 430.8k,351.4k (z 2930) while its leader waited 800 units on and 350 higher near the Emain Macha / Breifine seam
/// (430.4k,352.2k), until the stall recovery moved it after about 50 s. Read-only probe of the installed navmesh: is each
/// end on the mesh, does a path join them, and what the ground does in between.
/// </summary>
[Explicit("Read-only installed navmesh probe: the Emain Macha seam slope (2026-12-08)"), NonParallelizable]
public class UT_EmainSeamSlopeProbe
{
    [Test]
    public void RoutesUpTheSeamSlope()
    {
        string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
        Assert.That(root, Is.Not.Null.And.Not.Empty, "Set OFFLINE_DAOC_NAV_ROOT to an install's runtime/server folder");
        string previous = Environment.CurrentDirectory;
        var loaded = new List<Zone>();
        IntPtr detour = NativeLibrary.Load(Path.Combine(root, "lib", "Detour.dll"));
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(LocalPathfindingMgr).Assembly,
                (name, asm, search) => name == "lib/Detour" ? detour : IntPtr.Zero);
            Environment.CurrentDirectory = root;
            using var db = new SQLiteConnection($"Data Source={Path.GetFullPath("../data/opendaoc.sqlite3.db")};Read Only=True;Pooling=False;");
            db.Open();
            var nav = PathfindingProvider.LocalPathfindingMgr;
            Region region = (Region)typeof(UT_AuditedDungeonInstalledMesh)
                .GetMethod("BuildRegion", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { db, 200, loaded });
            var nodes = new WrappedPathfindingNode[4096];

            string Floor(Zone zone, Vector3 p)
            {
                // The runtime's own floor test (AutonomousNavigationSurface.TryFloor) and a wide one.
                var tight = nav.GetClosestPoint(zone, p, 2, 2, 128, nav.DefaultFilters);
                var wide = nav.GetClosestPoint(zone, p, 256, 256, 2048, nav.DefaultFilters);
                return $"tight={(tight.HasValue ? $"{tight.Value.X:0},{tight.Value.Y:0},{tight.Value.Z:0}" : "none")} " +
                       $"wide={(wide.HasValue ? $"{wide.Value.X:0},{wide.Value.Y:0},{wide.Value.Z:0}" : "none")}";
            }

            void Profile(Zone zone, Vector3 from, Vector3 to)
            {
                // The ground under the straight line, every tenth of the way.
                var points = Enumerable.Range(0, 11).Select(i =>
                {
                    Vector3 p = Vector3.Lerp(from, to, i / 10f);
                    var g = nav.GetClosestPoint(zone, new(p.X, p.Y, p.Z), 8, 8, 2048, nav.DefaultFilters);
                    return g.HasValue ? $"{g.Value.Z:0}" : "-";
                });
                TestContext.WriteLine($"  ground z along the line: {string.Join(" ", points)}");
            }

            void Route(string label, Vector3 from, Vector3 to)
            {
                Zone zone = region.GetZone((int)from.X, (int)from.Y);
                Zone toZone = region.GetZone((int)to.X, (int)to.Y);
                TestContext.WriteLine($"{label}: zones {zone?.ID}->{toZone?.ID}");
                TestContext.WriteLine($"  from {Floor(zone, from)}");
                TestContext.WriteLine($"  to   {Floor(toZone, to)}");
                if (zone != toZone) { TestContext.WriteLine("  (different zones: no single-zone path)"); return; }
                Profile(zone, from, to);
                foreach (var (name, start, end) in new[]
                         {
                             ("as logged", from, to),
                             ("floored", nav.GetClosestPoint(zone, from, 256, 256, 2048, nav.DefaultFilters) ?? from,
                                 nav.GetClosestPoint(zone, to, 256, 256, 2048, nav.DefaultFilters) ?? to)
                         })
                {
                    var path = nav.GetPathStraight(zone, start, end, nav.DefaultFilters, nodes);
                    int n = Math.Min(path.NodeCount, nodes.Length);
                    float length = 0;
                    for (int i = 1; i < n; i++) length += Vector3.Distance(nodes[i - 1].Position, nodes[i].Position);
                    string last = n > 0 ? $"{nodes[n - 1].Position.X:0},{nodes[n - 1].Position.Y:0},{nodes[n - 1].Position.Z:0}" : "-";
                    string sample = string.Join(" ", Enumerable.Range(0, n).Where(i => i < 8 || i == n - 1)
                        .Select(i => $"{nodes[i].Position.X:0},{nodes[i].Position.Y:0},{nodes[i].Position.Z:0}"));
                    TestContext.WriteLine($"  {name}: {path.Status} nodes={n} length={length:0} " +
                                          $"straight={Vector3.Distance(start, end):0} last={last} gapToEnd={(n > 0 ? Vector3.Distance(nodes[n - 1].Position, end) : -1):0}");
                    TestContext.WriteLine($"    {sample}");
                }
            }

            // member stall point -> where its leader stood (server.log, AUTONOMOUS_GROUP_MEMBER_STALLED)
            Route("15:02 Elaelenora -> Leofenorward", new(430816, 351536, 2931), new(430390, 352147, 3276));
            Route("02:20 Orlaaela -> Rianinaeron", new(430816, 351354, 2934), new(430434, 350067, 3380));
            Route("04:40 Gudeildveig -> Freiungerd", new(430771, 351552, 2967), new(430374, 352189, 3292));
            Route("02:23 Lorcelorgan -> Eogelelvan", new(431147, 350108, 3108), new(430304, 352192, 3403));
            Route("01:02 Evelallyn -> Linaalelle", new(430493, 350113, 3311), new(430968, 349687, 2877));
            // and back down, leader -> member
            Route("15:02 back down", new(430390, 352147, 3276), new(430816, 351536, 2931));

            // The pocket: which floor around the two stall points is joined to the leader's spot, and what the runtime's own
            // way off a cut-off scrap (AutonomousNavigationSurface.TryNearestWalkableFloor, 300 units) finds there.
            Zone emain = region.GetZone(430816, 351536);
            Vector3 leaderSpot = new(430390, 352147, 3277);
            foreach (Vector3 stall in new Vector3[] { new(430816, 351536, 2931), new(430816, 351354, 2934) })
            {
                bool exit = AutonomousRendezvousNavigation.HasLocalExit(nav, emain, stall);
                bool off = AutonomousNavigationSurface.TryNearestWalkableFloor(nav, emain, stall, 300, out Vector3 step);
                var toLeader = nav.GetPathStraight(emain, step, leaderSpot, nav.DefaultFilters, nodes);
                TestContext.WriteLine($"pocket {stall}: hasLocalExit={exit} nearestWalkable={off} step={step} " +
                                      $"distance={Vector3.Distance(stall, step):0} stepToLeader={toLeader.Status} nodes={toLeader.NodeCount}");
                var joined = new List<string>();
                var cut = new List<string>();
                for (int dx = -300; dx <= 300; dx += 100)
                    for (int dy = -300; dy <= 300; dy += 100)
                    {
                        var g = nav.GetClosestPoint(emain, new(stall.X + dx, stall.Y + dy, stall.Z), 16, 16, 64, nav.DefaultFilters);
                        if (!g.HasValue) continue;
                        var r = nav.GetPathStraight(emain, g.Value, leaderSpot, nav.DefaultFilters, nodes);
                        int n = Math.Min(r.NodeCount, nodes.Length);
                        bool reaches = r.Status == PathfindingStatus.PathFound && n > 0 && Vector3.Distance(nodes[n - 1].Position, leaderSpot) < 48;
                        (reaches ? joined : cut).Add($"({dx},{dy} z{g.Value.Z:0})");
                    }
                TestContext.WriteLine($"  cut off from the leader: {string.Join(" ", cut)}");
                TestContext.WriteLine($"  joined to the leader:   {string.Join(" ", joined)}");
            }
        }
        finally
        {
            foreach (var z in loaded) LocalPathfindingMgr.UnloadNavMesh(z);
            Environment.CurrentDirectory = previous;
        }
    }
}
