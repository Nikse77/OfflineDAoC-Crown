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
/// Owner 2026-12-08: the door check on keep paths (DoorLineBlocks) uses the 400-unit height tolerance meant for sight over a
/// gate; at Dun Lamfhota the closed upper door 9, 368 above the gatehouse floor, rejected every path to the courtyard.
/// Read-only probe over every keep with doors and an installed navmesh: walks routes from outside each door to the keep centre
/// and to the inner side of each door, and records, for every crossing of a door plane inside its match radius, the height gap
/// between the route and the door. A walking crossing of a door has a small gap; a door on another floor has a large one. The
/// distribution chooses the path tolerance. Set OFFLINE_DAOC_PROBE_OUT to a file to get the full table.
/// </summary>
[Explicit("Read-only installed navmesh probe: door height gaps on keep routes (2026-12-08)"), NonParallelizable]
public class UT_KeepDoorHeightProbe
{
    [Test]
    public void DoorHeightGaps()
    {
        string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
        Assert.That(root, Is.Not.Null.And.Not.Empty, "Set OFFLINE_DAOC_NAV_ROOT to an install's runtime/server folder");
        string outFile = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROBE_OUT");
        string previous = Environment.CurrentDirectory;
        IntPtr detour = NativeLibrary.Load(Path.Combine(root, "lib", "Detour.dll"));
        NativeLibrary.SetDllImportResolver(typeof(LocalPathfindingMgr).Assembly,
            (name, asm, search) => name == "lib/Detour" ? detour : IntPtr.Zero);
        var lines = new List<string> { "region\tkeep\tname\tdoor\tpostern\tgap\tdistance\tfrom\tto\tdoorFloorGap" };
        var loaded = new List<Zone>();
        try
        {
            Environment.CurrentDirectory = root;
            using var db = new SQLiteConnection($"Data Source={Path.GetFullPath("../data/opendaoc.sqlite3.db")};Read Only=True;Pooling=False;");
            db.Open();
            var nav = PathfindingProvider.LocalPathfindingMgr;
            var keeps = new List<(int Id, string Name, int Region, Vector3 P)>();
            using (var command = db.CreateCommand())
            {
                command.CommandText = "select KeepID, Name, Region, X, Y, Z from Keep";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    keeps.Add((reader.GetInt32(0), reader.GetString(1), reader.GetInt32(2), new(reader.GetInt32(3), reader.GetInt32(4), reader.GetInt32(5))));
            }
            var allDoors = new List<(int Id, Vector3 P, ushort Heading, bool Postern)>();
            using (var command = db.CreateCommand())
            {
                command.CommandText = "select InternalID, X, Y, Z, Heading, IsPostern from Door";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    allDoors.Add((reader.GetInt32(0), new(reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3)), (ushort)reader.GetInt32(4), reader.GetInt32(5) != 0));
            }
            var build = typeof(UT_AuditedDungeonInstalledMesh).GetMethod("BuildRegion", BindingFlags.NonPublic | BindingFlags.Static);
            var nodes = new WrappedPathfindingNode[256];
            int routes = 0, found = 0;
            foreach (int regionId in keeps.Select(k => k.Region).Distinct().OrderBy(r => r))
            {
                loaded.Clear();
                Region region = (Region)build.Invoke(null, new object[] { db, regionId, loaded });
                foreach (var keep in keeps.Where(k => k.Region == regionId))
                {
                    Zone zone = region.GetZone((int)keep.P.X, (int)keep.P.Y);
                    if (zone == null || !nav.HasNavmesh(zone)) { TestContext.WriteLine($"{keep.Name}: no navmesh"); continue; }
                    var doors = allDoors.Where(d => region.GetZone((int)d.P.X, (int)d.P.Y) != null &&
                        keeps.Where(k => k.Region == regionId).OrderBy(k => Vector2.Distance(new(k.P.X, k.P.Y), new(d.P.X, d.P.Y))).First().Id == keep.Id &&
                        Vector2.Distance(new(keep.P.X, keep.P.Y), new(d.P.X, d.P.Y)) < 3000).ToList();
                    if (doors.Count == 0) continue;
                    var normals = new Dictionary<int, (double X, double Y)>();
                    foreach (var d in doors)
                        if (AutonomousBattlegroundDoors.TryDoorOutwardNormal(d.Id % 100, d.Heading, d.P.X, d.P.Y, keep.P.X, keep.P.Y, out double nx, out double ny))
                            normals[d.Id] = (nx, ny);
                    var floorGap = doors.ToDictionary(d => d.Id, d =>
                    {
                        var floor = nav.GetFloorBeneath(zone, d.P + new Vector3(0, 0, 32), 1200, nav.DefaultFilters);
                        return floor.HasValue ? d.P.Z - floor.Value.Z : float.NaN;
                    });
                    Vector3? Snap(Vector3 p) => nav.GetClosestPoint(zone, p, 128, 128, 256, nav.DefaultFilters);
                    var origins = new List<(string Name, Vector3 P)>();
                    var targets = new List<(string Name, Vector3 P)> { ("centre", keep.P) };
                    foreach (var d in doors.Where(d => normals.ContainsKey(d.Id)))
                    {
                        var n = normals[d.Id];
                        origins.Add(($"out{d.Id % 100}", new((float)(d.P.X + n.X * 500), (float)(d.P.Y + n.Y * 500), d.P.Z)));
                        targets.Add(($"in{d.Id % 100}", new((float)(d.P.X - n.X * 300), (float)(d.P.Y - n.Y * 300), d.P.Z)));
                    }
                    foreach (var o in origins)
                    {
                        Vector3? a = Snap(o.P);
                        if (!a.HasValue) continue;
                        foreach (var t in targets)
                        {
                            Vector3? b = Snap(t.P);
                            if (!b.HasValue) continue;
                            routes++;
                            var path = nav.GetPathStraight(zone, a.Value, b.Value, nav.DefaultFilters, nodes);
                            if (path.Status != PathfindingStatus.PathFound) continue;
                            found++;
                            int count = Math.Min(path.NodeCount, nodes.Length);
                            for (int i = 1; i < count; i++)
                            {
                                Vector3 f = nodes[i - 1].Position, g = nodes[i].Position;
                                foreach (var d in doors)
                                {
                                    if (!normals.TryGetValue(d.Id, out var n)) continue;
                                    bool fo = AutonomousBattlegroundDoors.IsOutsideDoorPlane(f.X, f.Y, d.P.X, d.P.Y, n.X, n.Y);
                                    bool go = AutonomousBattlegroundDoors.IsOutsideDoorPlane(g.X, g.Y, d.P.X, d.P.Y, n.X, n.Y);
                                    if (!AutonomousBattlegroundDoors.BlocksCrossing(fo, go, false)) continue;
                                    double sx = g.X - f.X, sy = g.Y - f.Y, len = sx * sx + sy * sy;
                                    double tt = len <= 0 ? 0 : Math.Clamp(((d.P.X - f.X) * sx + (d.P.Y - f.Y) * sy) / len, 0, 1);
                                    double dist = Math.Sqrt(Math.Pow(f.X + tt * sx - d.P.X, 2) + Math.Pow(f.Y + tt * sy - d.P.Y, 2));
                                    int radius = AutonomousBattlegroundDoors.DoorMatchRadius(640, d.Id % 100);
                                    if (dist > radius) continue;
                                    double gap = Math.Abs(f.Z + tt * (g.Z - f.Z) - d.P.Z);
                                    lines.Add($"{regionId}\t{keep.Id}\t{keep.Name}\t{d.Id}\t{(d.Postern ? 1 : 0)}\t{gap:0}\t{dist:0}\t{o.Name}\t{t.Name}\t{floorGap[d.Id]:0}");
                                }
                            }
                        }
                    }
                }
                foreach (var z in loaded) LocalPathfindingMgr.UnloadNavMesh(z);
                loaded.Clear();
            }
            TestContext.WriteLine($"routes {routes}, found {found}, crossings {lines.Count - 1}");
            var gaps = lines.Skip(1).Select(l => double.Parse(l.Split('\t')[5])).ToList();
            foreach (int bucket in Enumerable.Range(0, 17))
                TestContext.WriteLine($"gap {bucket * 25,3}-{bucket * 25 + 24,3}: {gaps.Count(g => g >= bucket * 25 && g < bucket * 25 + 25)}");
            TestContext.WriteLine($"gap >= 425: {gaps.Count(g => g >= 425)}");
            if (!string.IsNullOrEmpty(outFile)) File.WriteAllLines(outFile, lines);
        }
        finally
        {
            foreach (var z in loaded) LocalPathfindingMgr.UnloadNavMesh(z);
            Environment.CurrentDirectory = previous;
        }
    }
}
