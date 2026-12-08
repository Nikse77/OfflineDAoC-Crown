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
/// Owner 2026-12-08 (first relic raid on Dun Lamfhota): with gate 1 broken the bots inside the gatehouse found no path to the
/// courtyard (NoPathFound to every post). Read-only probe of the installed navmesh: which door polygons each Dun Lamfhota door
/// takes with the 64 and the 96-unit box, in registration order, and whether the gatehouse reaches the courtyard once the
/// closed doors block their polygons. Loads its own copy of the meshes; the server is not touched.
/// </summary>
[Explicit("Read-only installed navmesh probe: Dun Lamfhota gatehouse after gate 1 falls (2026-12-08)"), NonParallelizable]
public class UT_LamfhotaGatehouseProbe
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate EDtStatus UpdateFlagsFn(IntPtr mesh, ulong[] polyRefs, int count, EDtPolyFlags remove, EDtPolyFlags add);

    [Test]
    public void GatehouseToCourtyard()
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
            var updateFlags = System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<UpdateFlagsFn>(NativeLibrary.GetExport(detour, "UpdateFlags"));
            Environment.CurrentDirectory = root;
            using var db = new SQLiteConnection($"Data Source={Path.GetFullPath("../data/opendaoc.sqlite3.db")};Read Only=True;Pooling=False;");
            db.Open();
            var nav = PathfindingProvider.LocalPathfindingMgr;
            Region region = (Region)typeof(UT_AuditedDungeonInstalledMesh)
                .GetMethod("BuildRegion", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { db, 200, loaded });
            Zone zone = region.GetZone(348544, 372000);
            TestContext.WriteLine($"zone {zone.ID} {zone.Description}");
            var near = typeof(LocalPathfindingMgr).GetMethod("GetNearestPolys", BindingFlags.NonPublic | BindingFlags.Static);
            var meshPtr = typeof(LocalPathfindingMgr).GetMethod("TryGetMeshPtr", BindingFlags.NonPublic | BindingFlags.Static);

            var doors = new List<(int Id, Vector3 P, bool Closed)>();
            using (var command = db.CreateCommand())
            {
                command.CommandText = "select InternalID, X, Y, Z from Door where InternalID between 211999901 and 211999911 order by rowid";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    int id = reader.GetInt32(0);
                    // The raid's state: gate 1 broken (open), door 2 always open, every other door closed.
                    doors.Add((id, new(reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3)), id % 100 is not (1 or 2)));
                }
            }
            TestContext.WriteLine("registration order: " + string.Join(",", doors.Select(d => d.Id % 100)));
            double keepX, keepY;
            using (var command = db.CreateCommand())
            {
                command.CommandText = "select X, Y from Keep where KeepID = 111";
                using var reader = command.ExecuteReader();
                Assert.That(reader.Read(), Is.True);
                keepX = reader.GetInt32(0); keepY = reader.GetInt32(1);
            }
            var doorInfo = new List<(int Id, Vector3 P, ushort Heading, bool Passable)>();
            using (var command = db.CreateCommand())
            {
                command.CommandText = "select InternalID, X, Y, Z, Heading, IsPostern from Door where InternalID between 211999901 and 211999911";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    int id = reader.GetInt32(0);
                    // In game: gate 1 broken, door 2 always open; every other door alive and closed (posterns are not attackable).
                    bool passable = AutonomousBattlegroundDoors.DoorIsPassable(eRealm.Albion, eRealm.Hibernia, reader.GetInt32(5) == 0,
                        id % 100 != 1, id % 100 is 1 or 2);
                    doorInfo.Add((id, new(reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3)), (ushort)reader.GetInt32(4), passable));
                }
            }
            TestContext.WriteLine($"keep centre {keepX},{keepY}; passable doors: {string.Join(",", doorInfo.Where(x => x.Passable).Select(x => x.Id % 100))}");

            ulong[] Polys(Vector3 p, EDtPolyFlags[] mask, float extent) =>
                (ulong[])near.Invoke(null, new object[] { zone, p, mask, 12, extent });

            // Raw coverage: every door polygon (open or closed) inside each door's box, before any registration.
            foreach (float extent in new[] { 64f, 96f })
            {
                var any = new[] { EDtPolyFlags.AnyDoor, (EDtPolyFlags)0 };
                var boxes = doors.ToDictionary(d => d.Id, d => Polys(d.P, any, extent));
                foreach (var d in doors)
                {
                    var shared = doors.Where(o => o.Id != d.Id && boxes[o.Id].Intersect(boxes[d.Id]).Any()).Select(o => o.Id % 100);
                    TestContext.WriteLine($"box {extent}: door {d.Id % 100} at {d.P}: {boxes[d.Id].Length} door polygons; shared with doors [{string.Join(",", shared)}]");
                }
            }

            Vector3 gatehouse = new(348470, 371750, 4883), outsideSouth = new(348544, 371000, 4850), outsideEast = new(349901, 372575, 4853);
            (string Name, Vector3 P)[] posts =
            {
                ("post 348305,372434", new(348305, 372434, 4883)), ("post 348774,372536", new(348774, 372536, 4883)),
                ("post 348070,372383", new(348070, 372383, 4883)), ("post 348598,372497", new(348598, 372497, 4883)),
                ("reached 348187,372408", new(348187, 372408, 4883)), ("ram spot 348518,372726", new(348518, 372726, 4918)),
                ("door 2 passage 348544,372150", new(348544, 372150, 4880)),
            };

            foreach (float extent in new[] { 64f, 96f })
            {
                foreach (var z in loaded) { LocalPathfindingMgr.UnloadNavMesh(z); LocalPathfindingMgr.LoadNavMesh(z); }
                object[] args = { zone, IntPtr.Zero };
                Assert.That((bool)meshPtr.Invoke(null, args), Is.True);
                IntPtr mesh = (IntPtr)args[1];
                var doorMask = new[] { EDtPolyFlags.Door, (EDtPolyFlags)0 };
                // As DoorMgr: in order, a door takes the Door polygons still free in its box and flags them by its state.
                foreach (var d in doors)
                {
                    ulong[] refs = Polys(d.P, doorMask, extent);
                    if (refs.Length > 0)
                        updateFlags(mesh, refs, refs.Length, d.Closed ? EDtPolyFlags.Door : EDtPolyFlags.BlockingDoor,
                            d.Closed ? EDtPolyFlags.BlockingDoor : EDtPolyFlags.Door);
                    TestContext.WriteLine($"register {extent}: door {d.Id % 100} {(d.Closed ? "closed" : "open")} took {refs.Length} polygons [{string.Join(",", refs.Select(r => r.ToString("X")))}]");
                }

                void Route(string label, Vector3 from, Vector3 to)
                {
                    var a = nav.GetClosestPoint(zone, from, 96, 96, 512, nav.DefaultFilters);
                    var b = nav.GetClosestPoint(zone, to, 96, 96, 512, nav.DefaultFilters);
                    if (!a.HasValue || !b.HasValue) { TestContext.WriteLine($"  {label}: floor missing ({a.HasValue}/{b.HasValue})"); return; }
                    var nodes = new WrappedPathfindingNode[256];
                    string Run(EDtPolyFlags[] filters)
                    {
                        var path = nav.GetPathStraight(zone, a.Value, b.Value, filters, nodes);
                        Vector3 last = path.NodeCount > 0 ? nodes[path.NodeCount - 1].Position : a.Value;
                        int blocking = 0;
                        for (int i = 0; i < path.NodeCount; i++) if ((nodes[i].Flags & EDtPolyFlags.BlockingDoor) != 0) blocking++;
                        return $"{path.Status} nodes={path.NodeCount} remaining={Vector3.Distance(last, b.Value):0} blockingNodes={blocking} last={last}";
                    }
                    TestContext.WriteLine($"  {label}: default {Run(nav.DefaultFilters)} | avoiding closed doors {Run(nav.BlockingDoorAvoidanceFilters)}");
                }
                // As DoorAwareNavigation.PathCrossesClosedDoor / Passable for a frontier objective (Albion bot, Hibernia keep):
                // every segment against every door that is not passable, with the 640 match for door 1, 128 for the others,
                // and the frontier move height tolerance; every node against its nearest door in match range.
                void DoorChecks(string label, Vector3 from, Vector3 to)
                {
                    var a = nav.GetClosestPoint(zone, from, 96, 96, 512, nav.DefaultFilters);
                    var b = nav.GetClosestPoint(zone, to, 96, 96, 512, nav.DefaultFilters);
                    if (!a.HasValue || !b.HasValue) return;
                    var nodes = new WrappedPathfindingNode[256];
                    var path = nav.GetPathStraight(zone, a.Value, b.Value, nav.DefaultFilters, nodes);
                    var crossings = new List<string>();
                    for (int i = 1; i < path.NodeCount; i++)
                        foreach (var dd in doorInfo)
                        {
                            if (dd.Passable) continue;
                            if (!AutonomousBattlegroundDoors.TryDoorOutwardNormal(dd.Id % 100, dd.Heading, dd.P.X, dd.P.Y, keepX, keepY, out double ox, out double oy)) continue;
                            Vector3 f = nodes[i - 1].Position, t2 = nodes[i].Position;
                            bool fo = AutonomousBattlegroundDoors.IsOutsideDoorPlane(f.X, f.Y, dd.P.X, dd.P.Y, ox, oy);
                            bool to2 = AutonomousBattlegroundDoors.IsOutsideDoorPlane(t2.X, t2.Y, dd.P.X, dd.P.Y, ox, oy);
                            if (!AutonomousBattlegroundDoors.BlocksCrossing(fo, to2, false)) continue;
                            double sx = t2.X - f.X, sy = t2.Y - f.Y, len = sx * sx + sy * sy;
                            double tt = len <= 0 ? 0 : Math.Clamp(((dd.P.X - f.X) * sx + (dd.P.Y - f.Y) * sy) / len, 0, 1);
                            double dist = Math.Sqrt(Math.Pow(f.X + tt * sx - dd.P.X, 2) + Math.Pow(f.Y + tt * sy - dd.P.Y, 2));
                            int radius = dd.Id % 100 == 1 ? 640 : 128;
                            double zz = f.Z + tt * (t2.Z - f.Z);
                            if (dist <= radius && Math.Abs(zz - dd.P.Z) <= AutonomousBattlegroundDoors.DoorHeightTolerance(false, true))
                                crossings.Add($"door {dd.Id % 100} (segment {i}, {dist:0} units, height gap {Math.Abs(zz - dd.P.Z):0})");
                        }
                    var nodeDoors = new List<string>();
                    for (int i = 0; i < path.NodeCount; i++)
                    {
                        var n = nodes[i];
                        if ((n.Flags & EDtPolyFlags.AnyDoor) == 0) continue;
                        var nearest = doorInfo.Where(dd => Math.Sqrt(Math.Pow(dd.P.X - n.Position.X, 2) + Math.Pow(dd.P.Y - n.Position.Y, 2)) <= (dd.Id % 100 == 1 ? 640 : 128))
                            .OrderBy(dd => Math.Pow(dd.P.X - n.Position.X, 2) + Math.Pow(dd.P.Y - n.Position.Y, 2)).FirstOrDefault();
                        nodeDoors.Add($"node {i} on a door polygon -> nearest door {(nearest.Id == 0 ? "none" : (nearest.Id % 100).ToString())} {(nearest.Id == 0 ? "" : nearest.Passable ? "passable" : "CLOSED")}");
                    }
                    TestContext.WriteLine($"  door check {label}: {path.Status} nodes={path.NodeCount}; closed-door crossings [{string.Join("; ", crossings)}]; {string.Join("; ", nodeDoors)}");
                }
                TestContext.WriteLine($"door-aware checks with the {extent}-unit box:");
                foreach (var (name, p) in posts)
                {
                    DoorChecks($"gatehouse -> {name}", gatehouse, p);
                    DoorChecks($"outside south -> {name}", outsideSouth, p);
                }
                TestContext.WriteLine($"routes with the {extent}-unit box:");
                foreach (var (name, p) in posts)
                {
                    Route($"gatehouse -> {name}", gatehouse, p);
                    Route($"outside south -> {name}", outsideSouth, p);
                    Route($"outside east -> {name}", outsideEast, p);
                }
            }
        }
        finally
        {
            foreach (var z in loaded) LocalPathfindingMgr.UnloadNavMesh(z);
            Environment.CurrentDirectory = previous;
        }
    }
}
