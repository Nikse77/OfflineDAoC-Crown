using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Data.SQLite;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Tool (read only): the fixed patrol points of the twelve frontier zones on the installed meshes, from the grid candidates alone (no camps).
/// Env: OFFLINE_DAOC_NAV_ROOT (an install's runtime/server folder), OFFLINE_DAOC_PROOF_OUT (report file).
/// </summary>
[Explicit("Read-only installed navmesh probe: patrol points of the frontier zones"), NonParallelizable]
public class UT_PatrolPointsProbe
{
    [Test]
    public void ThePointsOfEveryFrontierZone()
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
            var candidates = typeof(AutonomousRvrPatrolPoints).GetMethod("Candidates", BindingFlags.NonPublic | BindingFlags.Static);
            foreach (var group in AutonomousRvrRoamZones.AllZones.GroupBy(z => z.Region))
            {
                Region region = (Region)typeof(UT_AuditedDungeonInstalledMesh).GetMethod("BuildRegion", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { db, (int)group.Key, loaded });
                foreach (var pz in group)
                {
                    Zone zone = region.Zones.FirstOrDefault(z => z.ID == pz.Zone);
                    if (zone == null || !nav.HasNavmesh(zone)) { lines.Add($"region {pz.Region} zone {pz.Zone}: no zone or mesh"); continue; }
                    var found = (List<Vector3>)candidates.Invoke(null, new object[] { nav, zone, Array.Empty<Vector3>() });
                    Vector3[] points = AutonomousRvrPatrolPoints.Spread(found, AutonomousRvrPatrolPoints.PointsPerZone, (a, b) => AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, a, b));
                    lines.Add($"region {pz.Region} zone {pz.Zone} {zone.Description}: {found.Count} of 100 grid candidates usable, {points.Length} points");
                    lines.Add("   " + string.Join(" ", points.Select(p => $"{p.X:0},{p.Y:0},{p.Z:0}")));
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    Vector3 reference = points[0];
                    var cut = points.Where(p => !AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, reference, p)).ToArray();
                    lines.Add($"   corridor from {reference.X:0},{reference.Y:0} to the other points: {points.Length - cut.Length} of {points.Length} connected in {clock.ElapsedMilliseconds} ms" +
                              (cut.Length == 0 ? "" : "; NOT connected: " + string.Join(" ", cut.Select(p => $"{p.X:0},{p.Y:0},{p.Z:0}"))));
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
