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
/// Tool (read only): can a bot pet that BOT_PET_STUCK_RECOVERY put back beside its owner (2026-11-07) walk to the owner on the
/// installed meshes? Each line of the pairs file is "region,fromX,fromY,fromZ,toX,toY,toZ" (the pet's stuck spot, the owner's spot).
/// Env: OFFLINE_DAOC_NAV_ROOT (an install's runtime/server folder), OFFLINE_DAOC_PAIRS (the pairs file), OFFLINE_DAOC_PROOF_OUT (report file).
/// </summary>
[Explicit("Read-only installed navmesh probe: stuck pets of 2026-11-07"), NonParallelizable]
public class UT_PetStuckProbe
{
    [Test]
    public void TheStuckPetsAreLookedUpOnTheMesh()
    {
        string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
        string pairsFile = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PAIRS");
        string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
        Assume.That(root != null && pairsFile != null && output != null);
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
            foreach (string row in File.ReadAllLines(pairsFile))
            {
                string[] p = row.Split(',');
                if (p.Length < 7) continue;
                int regionId = int.Parse(p[0]);
                var from = new Vector3(float.Parse(p[1]), float.Parse(p[2]), float.Parse(p[3]));
                var to = new Vector3(float.Parse(p[4]), float.Parse(p[5]), float.Parse(p[6]));
                if (!regions.TryGetValue(regionId, out Region region))
                    regions[regionId] = region = (Region)typeof(UT_AuditedDungeonInstalledMesh)
                        .GetMethod("BuildRegion", BindingFlags.NonPublic | BindingFlags.Static)
                        .Invoke(null, new object[] { db, regionId, loaded });
                Zone zoneFrom = region.GetZone((int)from.X, (int)from.Y);
                Zone zoneTo = region.GetZone((int)to.X, (int)to.Y);
                lines.Add($"== region {regionId}: pet {from:0} (zone {zoneFrom?.ID}) -> owner {to:0} (zone {zoneTo?.ID}), {Vector2.Distance(new(from.X, from.Y), new(to.X, to.Y)):0} apart");
                if (zoneFrom == null || zoneTo == null) { lines.Add("   a zone is missing"); continue; }
                Vector3 snapFrom = from, snapTo = to;
                bool onFrom = nav.TrySnapToMesh(zoneFrom, ref snapFrom, 128);
                bool onTo = nav.TrySnapToMesh(zoneTo, ref snapTo, 128);
                lines.Add($"   pet on mesh within 128: {onFrom} (snap {snapFrom:0}); owner on mesh within 128: {onTo} (snap {snapTo:0})");
                if (zoneFrom == zoneTo && onFrom && onTo)
                {
                    var nodes = ArrayPool<WrappedPathfindingNode>.Shared.Rent(512);
                    try
                    {
                        PathfindingResult result = nav.GetPathStraight(zoneFrom, snapFrom, snapTo, nav.DefaultFilters, nodes);
                        Vector3 end = result.NodeCount > 0 ? nodes[result.NodeCount - 1].Position : snapFrom;
                        lines.Add($"   path: {result.Status}, {result.NodeCount} nodes, ends {Vector3.Distance(end, snapTo):0} from the owner");
                        lines.Add($"   line of sight: {nav.HasLineOfSight(zoneFrom, snapFrom, snapTo, nav.DefaultFilters)}");
                        if (Environment.GetEnvironmentVariable("OFFLINE_DAOC_NODES") == "1")
                            for (int n = 0; n < result.NodeCount; n++)
                                lines.Add($"   node {n}: {nodes[n].Position:0}");
                    }
                    finally { ArrayPool<WrappedPathfindingNode>.Shared.Return(nodes); }
                }
                else if (zoneFrom != zoneTo)
                    lines.Add("   the pet and the owner are in different zones (a border crossing)");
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
