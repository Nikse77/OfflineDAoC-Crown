using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Tool (read only): a bot stopped 64 units from a zone border and failed three routes (2026-11-08: region 200 x=385088 beside
/// Breifine's west border, region 100 x=720832 beside Jamtland Mountains' east border). For each line of the file
/// OFFLINE_DAOC_CROSSINGS ("region,x,y,z,goalX,goalY") prints the zone step the route takes, the path from the stop to the step's
/// inside point, and the path from the step's outside point to the goal. Env: OFFLINE_DAOC_NAV_ROOT, OFFLINE_DAOC_PROOF_OUT.
/// </summary>
[Explicit("Read-only installed navmesh probe: zone border crossing of the stopped marchers"), NonParallelizable]
public class UT_ZoneCrossingProbe
{
    [Test]
    public void TheCrossingsOfTheStoppedMarchers()
    {
        string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
        string file = Environment.GetEnvironmentVariable("OFFLINE_DAOC_CROSSINGS");
        string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
        Assume.That(root != null && file != null && output != null);
        string previous = Environment.CurrentDirectory;
        var lines = new List<string>();
        var loaded = new List<Zone>();
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(LocalPathfindingMgr).Assembly,
                (name, asm, search) => name == "lib/Detour" ? NativeLibrary.Load(Path.Combine(root, "lib", "Detour.dll")) : IntPtr.Zero);
            Environment.CurrentDirectory = root;
            using var db = new SQLiteConnection($"Data Source={Path.GetFullPath("../data/opendaoc.sqlite3.db")};Read Only=True;Pooling=False;");
            db.Open();
            var nav = PathfindingProvider.LocalPathfindingMgr;
            var regions = new Dictionary<int, Region>();
            foreach (string row in File.ReadAllLines(file))
            {
                string[] p = row.Split(',');
                if (p.Length < 6) continue;
                int regionId = int.Parse(p[0]);
                if (!regions.TryGetValue(regionId, out Region region))
                    regions[regionId] = region = (Region)typeof(UT_AuditedDungeonInstalledMesh)
                        .GetMethod("BuildRegion", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { db, regionId, loaded });
                Vector3 from = new(float.Parse(p[1]), float.Parse(p[2]), float.Parse(p[3]));
                Zone fromZone = region.GetZone((int)from.X, (int)from.Y);
                float gx = float.Parse(p[4]), gy = float.Parse(p[5]);
                Zone goalZone = region.GetZone((int)gx, (int)gy);
                Vector3? goalFloor = goalZone == null ? null : nav.GetClosestPoint(goalZone, new Vector3(gx, gy, 6000), 256, 256, 16000, nav.DefaultFilters);
                lines.Add($"== region {regionId}: stop {from:0} (zone {fromZone?.ID}) -> goal {gx:0},{gy:0} (zone {goalZone?.ID}, floor {goalFloor:0})");
                if (fromZone == null || goalZone == null || !goalFloor.HasValue) { lines.Add("   zone or goal floor missing"); continue; }
                Vector3 goal = goalFloor.Value;
                if (fromZone == goalZone) { lines.Add("   same zone"); continue; }
                bool step = AutonomousZoneItinerary.TryNextStep(region, fromZone, goalZone, from, goal, nav,
                    out AutonomousZoneBoundaryRouting.Step next, zone => true);
                lines.Add($"   zone step ok={step} inside={next.Inside:0} outside={next.Outside:0}");
                if (!step) continue;
                lines.Add("   stop -> inside: " + Describe(nav, fromZone, from, next.Inside));
                Zone nextZone = region.GetZone((int)next.Outside.X, (int)next.Outside.Y);
                lines.Add($"   outside zone {nextZone?.ID}; outside -> goal: " + (nextZone == goalZone ? Describe(nav, nextZone, next.Outside, goal) : "another zone in between"));
                if (nextZone == goalZone)
                    lines.Add($"   the itinerary's own proof (up to 16 partial legs): complete={AutonomousZoneItinerary.HasDirectCorridor(nav, nextZone, next.Outside, goal)}, " +
                              $"walk length {AutonomousZoneItinerary.CorridorLength(nav, nextZone, next.Outside, goal):0}");
            }
        }
        finally
        {
            foreach (var z in loaded) LocalPathfindingMgr.UnloadNavMesh(z);
            Environment.CurrentDirectory = previous;
        }
        File.WriteAllLines(output, lines);
        foreach (string l in lines) TestContext.Progress.WriteLine(l);
    }

    private static string Describe(IPathfindingMgr nav, Zone zone, Vector3 from, Vector3 to)
    {
        Span<WrappedPathfindingNode> nodes = stackalloc WrappedPathfindingNode[512];
        PathfindingResult r = nav.GetPathStraight(zone, from, to, nav.DefaultFilters, nodes);
        Vector3 last = r.NodeCount > 0 ? nodes[Math.Min(r.NodeCount, nodes.Length) - 1].Position : from;
        return $"{r.Status}, {r.NodeCount} nodes, ends {Vector3.Distance(last, to):0} from the target (straight {Vector3.Distance(from, to):0})";
    }
}
