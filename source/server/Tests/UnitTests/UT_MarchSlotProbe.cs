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
/// Tool (read only): is a march goal on walkable floor? The two goals of the 2026-11-07 zone seam cycles (Fiaindra to Breifine,
/// Eirunardis to Jamtland) are looked up on the installed meshes with growing search boxes.
/// Env: OFFLINE_DAOC_NAV_ROOT (an install's runtime/server folder), OFFLINE_DAOC_PROOF_OUT (report file).
/// </summary>
[Explicit("Read-only installed navmesh probe: march goals of 2026-11-07"), NonParallelizable]
public class UT_MarchSlotProbe
{
    [Test]
    public void TheMarchGoalsAreLookedUpOnTheFloor()
    {
        string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
        string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
        Assume.That(root != null && output != null);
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
            var goals = new (ushort Region, string Label, Vector3 Goal)[]
            {
                (200, "Fiaindra, march to rvr-keep-101", new Vector3(387823, 384099, 3766)),
                (100, "Eirunardis, march to rvr-keep-75", new Vector3(666549, 610489, 9509)),
            };
            foreach (var g in goals)
            {
                Region region = (Region)typeof(UT_AuditedDungeonInstalledMesh)
                    .GetMethod("BuildRegion", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { db, (int)g.Region, loaded });
                Zone zone = region.GetZone((int)g.Goal.X, (int)g.Goal.Y);
                lines.Add($"== {g.Label}: goal {g.Goal:0} zone {zone?.ID} {zone?.Description}");
                foreach (float box in new[] { 32f, 64f, 128f, 256f, 512f })
                {
                    Vector3? floor = nav.GetClosestPoint(zone, g.Goal, box, box, 600, nav.DefaultFilters);
                    lines.Add(floor.HasValue
                        ? $"   box {box}: floor {floor.Value:0} ({Vector3.Distance(floor.Value, g.Goal):0} away, dz {floor.Value.Z - g.Goal.Z:0})"
                        : $"   box {box} (height 600): no floor");
                }
                Vector3? any = nav.GetClosestPoint(zone, g.Goal, 2000, 2000, 9000, nav.DefaultFilters);
                lines.Add(any.HasValue ? $"   widest (2000, height 9000): floor {any.Value:0}" : "   widest (2000, height 9000): no floor");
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
