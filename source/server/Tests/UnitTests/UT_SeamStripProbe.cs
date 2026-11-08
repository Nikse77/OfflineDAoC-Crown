using System;
using System.Buffers;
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
/// Tool (read only): is the strip of a zone along a border connected to the zone's own ground? 2026-11-08: Hibernian bots marching
/// along x=385088 (64 units inside Breifine, zone 212, beside Cruachan Gorge) failed three routes in a row at y 354k-367k.
/// Env: OFFLINE_DAOC_NAV_ROOT (an install's runtime/server folder), OFFLINE_DAOC_STRIP (region,x,yFrom,yTo,step,eastOffset), OFFLINE_DAOC_PROOF_OUT.
/// </summary>
[Explicit("Read-only installed navmesh probe: border strip of a zone"), NonParallelizable]
public class UT_SeamStripProbe
{
    [Test]
    public void TheStripAlongABorderIsConnectedToTheZone()
    {
        string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
        string spec = Environment.GetEnvironmentVariable("OFFLINE_DAOC_STRIP");
        string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
        Assume.That(root != null && spec != null && output != null);
        string[] s = spec.Split(',');
        int regionId = int.Parse(s[0]), x = int.Parse(s[1]), y0 = int.Parse(s[2]), y1 = int.Parse(s[3]), step = int.Parse(s[4]), east = int.Parse(s[5]);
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
            Region region = (Region)typeof(UT_AuditedDungeonInstalledMesh)
                .GetMethod("BuildRegion", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { db, regionId, loaded });
            Zone zone = region.GetZone(x, y0);
            lines.Add($"zone {zone?.ID}: x {zone?.XOffset}..{zone?.XOffset + zone?.Width}, y {zone?.YOffset}..{zone?.YOffset + zone?.Height}");
            Vector3? previousStrip = null;
            for (int y = y0; y <= y1; y += step)
            {
                // every walkable level at this x,y: probe heights from low to high
                var levels = new List<float>();
                for (float z = 0; z < 16000; z += 250)
                {
                    Vector3? p = nav.GetClosestPoint(zone, new Vector3(x, y, z), 32, 32, 160, nav.DefaultFilters);
                    if (p.HasValue && !levels.Exists(l => MathF.Abs(l - p.Value.Z) < 40)) levels.Add(p.Value.Z);
                }
                if (levels.Count == 0) { lines.Add($"y={y}: no mesh at x={x}"); continue; }
                foreach (float level in levels)
                {
                    Vector3 strip = new(x, y, level);
                    Vector3? inner = nav.GetClosestPoint(zone, new Vector3(x + east, y, level), 64, 64, 400, nav.DefaultFilters);
                    string toInner = "no mesh east";
                    if (inner.HasValue)
                    {
                        var nodes = ArrayPool<WrappedPathfindingNode>.Shared.Rent(512);
                        try
                        {
                            var r = nav.GetPathStraight(zone, strip, inner.Value, nav.DefaultFilters, nodes);
                            Vector3 end = r.NodeCount > 0 ? nodes[r.NodeCount - 1].Position : strip;
                            toInner = $"{r.Status} {r.NodeCount} nodes, ends {Vector3.Distance(end, inner.Value):0} from {inner.Value:0}";
                        }
                        finally { ArrayPool<WrappedPathfindingNode>.Shared.Return(nodes); }
                    }
                    string toPrev = "-";
                    if (previousStrip.HasValue)
                    {
                        var nodes = ArrayPool<WrappedPathfindingNode>.Shared.Rent(512);
                        try
                        {
                            var r = nav.GetPathStraight(zone, strip, previousStrip.Value, nav.DefaultFilters, nodes);
                            Vector3 end = r.NodeCount > 0 ? nodes[r.NodeCount - 1].Position : strip;
                            toPrev = $"{r.Status} ends {Vector3.Distance(end, previousStrip.Value):0}";
                        }
                        finally { ArrayPool<WrappedPathfindingNode>.Shared.Return(nodes); }
                    }
                    string toTarget = "";
                    string target = Environment.GetEnvironmentVariable("OFFLINE_DAOC_STRIP_TARGET");
                    if (target != null)
                    {
                        string[] t = target.Split(',');
                        Vector3 goal = new(float.Parse(t[0]), float.Parse(t[1]), float.Parse(t[2]));
                        var nodes = ArrayPool<WrappedPathfindingNode>.Shared.Rent(512);
                        try
                        {
                            var r = nav.GetPathStraight(zone, strip, goal, nav.DefaultFilters, nodes);
                            Vector3 end = r.NodeCount > 0 ? nodes[r.NodeCount - 1].Position : strip;
                            toTarget = $"; to target {r.Status}, ends {Vector3.Distance(end, goal):0} short";
                        }
                        finally { ArrayPool<WrappedPathfindingNode>.Shared.Return(nodes); }
                    }
                    lines.Add($"y={y} z={level:0} levels={levels.Count}: east {toInner}; to previous strip point {toPrev}{toTarget}");
                    previousStrip = strip;
                }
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
}
