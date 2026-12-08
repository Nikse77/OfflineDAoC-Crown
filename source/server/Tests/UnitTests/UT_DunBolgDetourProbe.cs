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
/// Owner 2026-12-08 (first relic raid, march on Dun Lamfhota): three times the march leader reached the detour point south of
/// Dun Bolg (400.8k,356.9k) and walked back east to 412-418k before the detour sent it west again. Read-only probe of the
/// installed navmesh: where the routes from the detour point toward the march road's next point and the keep really go.
/// </summary>
[Explicit("Read-only installed navmesh probe: the Dun Bolg detour point (2026-12-08)"), NonParallelizable]
public class UT_DunBolgDetourProbe
{
    [Test]
    public void RoutesFromTheDetourPoint()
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
            foreach (var z in region.Zones.Where(z => z.XOffset <= 430000 && z.XOffset + z.Width > 340000 && z.YOffset <= 375000 && z.YOffset + z.Height > 345000))
                TestContext.WriteLine($"zone {z.ID} {z.Description} x {z.XOffset}-{z.XOffset + z.Width} y {z.YOffset}-{z.YOffset + z.Height} navmesh={nav.HasNavmesh(z)}");
            var nodes = new WrappedPathfindingNode[4096];
            void Route(string label, Vector3 from, Vector3 to)
            {
                Zone zone = region.GetZone((int)from.X, (int)from.Y);
                Zone toZone = region.GetZone((int)to.X, (int)to.Y);
                var a = nav.GetClosestPoint(zone, from, 256, 256, 2048, nav.DefaultFilters);
                var b = nav.GetClosestPoint(toZone, to, 256, 256, 2048, nav.DefaultFilters);
                TestContext.WriteLine($"{label}: zones {zone.ID}->{toZone.ID} floor {a} -> {b}");
                if (!a.HasValue || !b.HasValue || zone != toZone) return;
                var path = nav.GetPathStraight(zone, a.Value, b.Value, nav.DefaultFilters, nodes);
                int n = Math.Min(path.NodeCount, nodes.Length);
                float length = 0, maxX = a.Value.X;
                for (int i = 1; i < n; i++) { length += Vector3.Distance(nodes[i - 1].Position, nodes[i].Position); maxX = Math.Max(maxX, nodes[i].Position.X); }
                string sample = string.Join(" ", Enumerable.Range(0, n).Where(i => i < 6 || i % Math.Max(1, n / 12) == 0 || i == n - 1)
                    .Select(i => $"{nodes[i].Position.X:0},{nodes[i].Position.Y:0},{nodes[i].Position.Z:0}"));
                TestContext.WriteLine($"  {path.Status} nodes={n} length={length:0} straight={Vector2.Distance(new(a.Value.X, a.Value.Y), new(b.Value.X, b.Value.Y)):0} easternmostX={maxX:0}");
                TestContext.WriteLine($"  {sample}");
            }
            Vector3 detourPoint = new(400774, 356864, 5550);
            Route("detour point -> march road point 3 (385088,362208)", detourPoint, new(385088, 362208, 5550));
            Route("detour point -> where the leader turned back (418848,357060)", detourPoint, new(418848, 357060, 5550));
            Route("detour start (421115,356978) -> march road point 3", new(421115, 356978, 5550), new(385088, 362208, 5550));
            Route("leader at 10:25:55 (397195,360148) -> march road point 3", new(397195, 360148, 5550), new(385088, 362208, 5550));
        }
        finally
        {
            foreach (var z in loaded) LocalPathfindingMgr.UnloadNavMesh(z);
            Environment.CurrentDirectory = previous;
        }
    }
}
