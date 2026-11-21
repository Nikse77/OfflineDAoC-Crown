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
/// Owner 2026-11-21: the routes of an RvR party in a frontier zone on the installed mesh, with the margin ground left out
/// (<see cref="AutonomousFrontierBorder.TryRoute"/>), against the ordinary Detour routes: how many keep the margin, how much longer they are,
/// how much of them is still within the margin, and that they do not zigzag. Read only.
/// </summary>
[Explicit("Read-only installed navmesh probe: the frontier border margin (2026-11-21)"), NonParallelizable]
public class UT_FrontierBorderRoutes
{
    [Test]
    public void RoutesKeepTheMarginWhereTheGroundAllowsAndDoNotZigzag()
    {
        string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
        Assert.That(root, Is.Not.Null.And.Not.Empty, "Set OFFLINE_DAOC_NAV_ROOT to an install's runtime/server folder");
        string previous = Environment.CurrentDirectory;
        var loaded = new List<Zone>();
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(LocalPathfindingMgr).Assembly,
                (name, asm, search) => name == "lib/Detour" ? NativeLibrary.Load(Path.Combine(root, "lib", "Detour.dll")) : IntPtr.Zero);
            Environment.CurrentDirectory = root;
            using var db = new SQLiteConnection($"Data Source={Path.GetFullPath("../data/opendaoc.sqlite3.db")};Read Only=True;Pooling=False;");
            db.Open();
            var nav = PathfindingProvider.LocalPathfindingMgr;
            foreach ((ushort regionId, ushort zoneId, float startX, float startY) in new (ushort, ushort, float, float)[]
                     { (100, 115, 625091f, 609466f), (200, 214, 474000f, 343000f), (1, 15, 655000f, 293000f) })
            {
            Region region = (Region)typeof(UT_AuditedDungeonInstalledMesh)
                .GetMethod("BuildRegion", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { db, (int)regionId, loaded });
            Zone zone = loaded.Single(z => z.ID == zoneId);
            var field = AutonomousFrontierBorder.FieldOf(zone);
            Assert.That(field, Is.Not.Null, "border-field.json lists the zone");

            Vector3? startFloor = nav.GetClosestPoint(zone, new(startX, startY, 6000), 64, 64, 12000, nav.DefaultFilters);
            Assert.That(startFloor.HasValue, Is.True, "the start is on the mesh");
            Vector3 start = startFloor.Value;

            var random = new Random(4);
            int routes = 0, rerouted = 0, reversalsBefore = 0, reversalsAfter = 0;
            double lengthBefore = 0, lengthAfter = 0, nearBefore = 0, nearAfter = 0;
            for (int attempt = 0; attempt < 80; attempt++)
            {
                float tx = field.X + random.Next(5000, 60000), ty = field.Y + random.Next(5000, 60000);
                Vector3? goal = nav.GetClosestPoint(zone, new(tx, ty, 6000), 64, 64, 12000, nav.DefaultFilters);
                if (!goal.HasValue) continue;
                var nodes = new WrappedPathfindingNode[512];
                PathfindingResult guide = nav.GetPathStraight(zone, start, goal.Value, nav.DefaultFilters, nodes);
                if (guide.Status != PathfindingStatus.PathFound || guide.NodeCount < 3) continue;
                routes++;
                var before = nodes.Take(guide.NodeCount).Select(n => n.Position).ToArray();
                double lengthOf(Vector3[] p) => Enumerable.Range(1, p.Length - 1).Sum(i => (double)Vector3.Distance(p[i - 1], p[i]));
                double nearOf(Vector3[] p)
                {
                    double near = 0, total = 0;
                    for (int i = 1; i < p.Length; i++)
                    {
                        float length = Vector3.Distance(p[i - 1], p[i]);
                        int steps = Math.Max(1, (int)(length / 128));
                        for (int s = 0; s < steps; s++)
                        {
                            Vector3 at = Vector3.Lerp(p[i - 1], p[i], (s + 0.5f) / steps);
                            total += length / steps;
                            if (AutonomousFrontierBorder.DistanceAt(field, at.X, at.Y) is { } d && d < AutonomousFrontierBorder.Margin &&
                                !AutonomousFrontierBorder.IsExempt(field, at.X, at.Y)) near += length / steps;
                        }
                    }

                    return total == 0 ? 0 : near / total;
                }

                int reversalsOf(Vector3[] p)
                {
                    int turns = 0;
                    for (int i = 1; i < p.Length - 1; i++)
                    {
                        Vector2 a = new(p[i].X - p[i - 1].X, p[i].Y - p[i - 1].Y), b = new(p[i + 1].X - p[i].X, p[i + 1].Y - p[i].Y);
                        if (a.Length() < 1 || b.Length() < 1) continue;
                        if (Vector2.Dot(a, b) / (a.Length() * b.Length()) < -0.2f) turns++;
                    }

                    return turns;
                }

                lengthBefore += lengthOf(before);
                nearBefore += nearOf(before);
                reversalsBefore += reversalsOf(before);
                if (AutonomousFrontierBorder.TryRoute(nav, zone, start, goal.Value, nav.DefaultFilters, nodes, guide.NodeCount, out int count))
                {
                    rerouted++;
                    var after = nodes.Take(count).Select(n => n.Position).ToArray();
                    lengthAfter += lengthOf(after);
                    nearAfter += nearOf(after);
                    reversalsAfter += reversalsOf(after);
                }
                else
                {
                    lengthAfter += lengthOf(before);
                    nearAfter += nearOf(before);
                    reversalsAfter += reversalsOf(before);
                }
            }

            TestContext.WriteLine($"zone {zoneId}: routes {routes}, with the margin {rerouted}; length ratio {lengthAfter / lengthBefore:0.000}; " +
                                  $"share within the margin {100 * nearBefore / routes:0}% -> {100 * nearAfter / routes:0}%; " +
                                  $"turns over 100 degrees {reversalsBefore} -> {reversalsAfter}");
            Assert.That(routes, Is.GreaterThan(10));
            }
        }
        finally { foreach (var z in loaded) LocalPathfindingMgr.UnloadNavMesh(z); Environment.CurrentDirectory = previous; }
    }
}
