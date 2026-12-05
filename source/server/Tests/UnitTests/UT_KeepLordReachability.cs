using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.Keeps;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-05: diagnoses why the groups stay in the courtyard after the
    /// keep doors fall. Read-only proof against the installed world: the real Keep
    /// and Door rows and the real zone navmesh. Door states are simulated with the
    /// same DoorMgr registration and flag updates as the server; nothing is saved.
    ///
    /// Run explicitly with OFFLINE_DAOC_NAV_ROOT pointing at the installed runtime/server
    /// folder (the one that contains lib/Detour.dll and ..\data\opendaoc.sqlite3.db):
    ///   $env:OFFLINE_DAOC_NAV_ROOT='C:\...\playable\runtime\server'
    ///   dotnet test Tests/Tests.csproj --filter "FullyQualifiedName~UT_KeepLordReachability"
    /// The server must be stopped while the test runs.
    /// </summary>
    [TestFixture, Explicit("Read-only installed keep lord reachability"), NonParallelizable]
    public class UT_KeepLordReachability
    {
        private static readonly IObjectDatabase Empty =
            DispatchProxy.Create<IObjectDatabase, UT_UnobservedConcentration.EmptyReads>();

        private sealed class Server : GameServer
        {
            protected override IObjectDatabase DataBaseImpl => Empty;
        }

        private sealed class TestDoor : GameKeepDoor
        {
            public override int X { get; set; }
            public override int Y { get; set; }
            public override int Z { get; set; }
            public override Region CurrentRegion { get; set; }
            public override bool IsAlive => Alive;
            public override bool IsAttackableDoor => Attackable;
            public override bool IsPostern { get => Postern; set => Postern = value; }
            // The base name reads Component.Keep, which this fixture does not build.
            public override string Name { get => Postern ? "Postern Door" : "Keep Door"; set { } }
            public bool Alive { get; set; } = true;
            public bool Attackable { get; set; } = true;
            public bool Postern { get; set; }
        }

        private sealed class Mover : GameBot
        {
            private Mover() : base((OfflineWorldBotRecord)null) { }
            public override eRealm Realm { get; set; }
            public override int X { get; set; }
            public override int Y { get; set; }
            public override int Z { get; set; }
            public override Region CurrentRegion { get; set; }
        }

        private sealed record KeepRow(int KeepId, string Name, int X, int Y, int Z, eRealm Realm, ushort Region);
        private sealed record DoorRow(int Id, int X, int Y, int Z, bool Postern, eDoorState State, int Health, ushort Heading);
        private sealed record Scenario(string Name, int[] Open);

        private static readonly EDtPolyFlags[] DoorPolyFilters =
            [EDtPolyFlags.Door | EDtPolyFlags.BlockingDoor, 0];

        private string _previousDirectory;
        private GameServer _previousServer;
        private IPathfindingMgr _previousNavigation;
        private SQLiteConnection _database;
        private Region _region200;
        private Region _region1;
        private readonly List<Zone> _loaded = new();
        private readonly List<GameKeepDoor> _registered = new();

        [OneTimeSetUp]
        public void LoadInstalledWorld()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            Assert.That(root, Is.Not.Null.And.Not.Empty,
                "Set OFFLINE_DAOC_NAV_ROOT to the installed playable/runtime/server folder");

            _previousDirectory = Environment.CurrentDirectory;
            _previousServer = GameServer.Instance;
            _previousNavigation = PathfindingProvider.Instance;
            GameServer.LoadTestDouble((Server)RuntimeHelpers.GetUninitializedObject(typeof(Server)));

            try
            {
                NativeLibrary.SetDllImportResolver(typeof(LocalPathfindingMgr).Assembly,
                    (name, assembly, search) => name == "lib/Detour"
                        ? NativeLibrary.Load(Path.Combine(root, "lib", "Detour.dll"))
                        : IntPtr.Zero);
            }
            catch (InvalidOperationException)
            {
                // Another explicit fixture in the same test process already bound the resolver.
            }

            Environment.CurrentDirectory = root;
            string databasePath = Environment.GetEnvironmentVariable("OFFLINE_DAOC_DB_PATH") ??
                Path.GetFullPath(Path.Combine(root, "..", "data", "opendaoc.sqlite3.db"));
            _database = new SQLiteConnection($"Data Source={databasePath};Read Only=True;Pooling=False;");
            _database.Open();

            _region200 = UT_AuditedDungeonInstalledMesh.BuildRegion(_database, 200, _loaded);
            _region1 = UT_AuditedDungeonInstalledMesh.BuildRegion(_database, 1, _loaded);
            PathfindingProvider.SetPathfindingMgr(PathfindingProvider.LocalPathfindingMgr);
        }

        [OneTimeTearDown]
        public void RestoreWorld()
        {
            ClearDoorCaches();
            UnregisterDoors();
            _database?.Dispose();
            foreach (Zone zone in _loaded)
                LocalPathfindingMgr.UnloadNavMesh(zone);
            if (_previousDirectory != null)
                Environment.CurrentDirectory = _previousDirectory;
            GameServer.LoadTestDouble(_previousServer);
            PathfindingProvider.SetPathfindingMgr(_previousNavigation);
        }

        private KeepRow ReadKeep(int keepId)
        {
            using var command = _database.CreateCommand();
            command.CommandText = "select Name,X,Y,Z,Realm,Region from [Keep] where KeepID=@id";
            command.Parameters.AddWithValue("@id", keepId);
            using var reader = command.ExecuteReader();
            Assert.That(reader.Read(), Is.True, $"keep {keepId} row is missing");
            return new KeepRow(keepId, reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2),
                reader.GetInt32(3), (eRealm)reader.GetInt32(4), (ushort)reader.GetInt32(5));
        }

        private List<DoorRow> ReadDoors(KeepRow keep)
        {
            using var command = _database.CreateCommand();
            command.CommandText = "select InternalID,X,Y,Z,IsPostern,State,Health,Heading from Door " +
                "where abs(X-@x)<2500 and abs(Y-@y)<2500 order by rowid";
            command.Parameters.AddWithValue("@x", keep.X);
            command.Parameters.AddWithValue("@y", keep.Y);
            using var reader = command.ExecuteReader();
            var doors = new List<DoorRow>();
            while (reader.Read())
                doors.Add(new DoorRow(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2),
                    reader.GetInt32(3), reader.GetInt32(4) != 0,
                    (eDoorState)reader.GetInt32(5), reader.GetInt32(6), (ushort)reader.GetInt32(7)));
            return doors;
        }

        private static Zone ZoneOf(Region region, Vector3 point)
        {
            Zone zone = region.GetZone((int)point.X, (int)point.Y);
            Assert.That(zone, Is.Not.Null, $"no zone at {point}");
            return zone;
        }

        private static void RearmZone(Zone zone)
        {
            LocalPathfindingMgr.UnloadNavMesh(zone);
            LocalPathfindingMgr.LoadNavMesh(zone);
        }

        private void RegisterDoors(Region region, IEnumerable<DoorRow> doors, HashSet<int> bootOpen)
        {
            UnregisterDoors();
            // DoorMgr.Init registers doors in DbDoor row order, not id order: posterns can
            // take the shared polygons first, as the live Sursbrooke warning shows.
            foreach (DoorRow row in doors)
            {
                var door = new TestDoor
                {
                    CurrentRegion = region,
                    DoorId = row.Id,
                    X = row.X,
                    Y = row.Y,
                    Z = row.Z,
                    Heading = row.Heading,
                    Postern = row.Postern,
                    Attackable = !row.Postern,
                    State = bootOpen.Contains(row.Id) ? eDoorState.Open : eDoorState.Closed
                };
                DoorMgr.RegisterDoor(door);
                _registered.Add(door);
            }
        }

        private void UnregisterDoors()
        {
            foreach (GameKeepDoor door in _registered)
                DoorMgr.UnregisterDoor(door.DoorId);
            _registered.Clear();
        }

        private static int RegisteredPolyCount(GameDoorBase door)
        {
            FieldInfo field = typeof(LocalPathfindingMgr).GetField("_doorPolyRefs",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, "LocalPathfindingMgr._doorPolyRefs was not found");
            var refs = (Dictionary<GameDoorBase, ulong[]>)field.GetValue(null);
            return refs != null && refs.TryGetValue(door, out ulong[] polys) ? polys.Length : 0;
        }

        private static (Vector3 Min, Vector3 Max, int Count)? ApproximateDoorBounds(
            IPathfindingMgr nav, Zone zone, GameKeepDoor door)
        {
            Vector3? min = null;
            Vector3? max = null;
            int count = 0;
            for (int dx = -200; dx <= 200; dx += 50)
            for (int dy = -200; dy <= 200; dy += 50)
            for (int dz = -64; dz <= 64; dz += 64)
            {
                Vector3 sample = new(door.X + dx, door.Y + dy, door.Z + dz);
                Vector3? floor = nav.GetClosestPoint(zone, sample, 8, 8, 64, DoorPolyFilters);
                if (!floor.HasValue ||
                    Vector2.Distance(new(floor.Value.X, floor.Value.Y), new(door.X, door.Y)) > 300)
                    continue;
                count++;
                min = min.HasValue ? Vector3.Min(min.Value, floor.Value) : floor.Value;
                max = max.HasValue ? Vector3.Max(max.Value, floor.Value) : floor.Value;
            }
            return min.HasValue && max.HasValue ? (min.Value, max.Value, count) : null;
        }

        private static string DescribeFilter(EDtPolyFlags[] filters) =>
            string.Join("|", filters.Select(flag => flag.ToString()));

        private static void PrintDoorSummary(IPathfindingMgr nav, Zone zone, IEnumerable<GameKeepDoor> doors)
        {
            foreach (GameKeepDoor door in doors)
            {
                int polyCount = RegisteredPolyCount(door);
                (Vector3 Min, Vector3 Max, int Count)? bounds = ApproximateDoorBounds(nav, zone, door);
                string box = bounds.HasValue
                    ? $"{bounds.Value.Min.X:0},{bounds.Value.Min.Y:0},{bounds.Value.Min.Z:0}..{bounds.Value.Max.X:0},{bounds.Value.Max.Y:0},{bounds.Value.Max.Z:0} samples={bounds.Value.Count}"
                    : "none";
                TestContext.WriteLine(
                    $"door={door.DoorId} postern={door.IsPostern} state={door.State} registeredPolys={polyCount} " +
                    $"searchBox={door.X - 64},{door.Y - 64},{door.Z - 128}..{door.X + 64},{door.Y + 64},{door.Z + 128} " +
                    $"doorPolySamplesBBox={box}");
            }
        }

        private static void RunPath(IPathfindingMgr nav, Zone zone, Vector3 start, Vector3 end,
            IEnumerable<GameKeepDoor> doors, IEnumerable<Vector3> proximityPoints, string label)
        {
            foreach (EDtPolyFlags[] filters in new[] { nav.DefaultFilters, nav.BlockingDoorAvoidanceFilters })
            {
                var nodes = new WrappedPathfindingNode[512];
                PathfindingResult result = nav.GetPathStraight(zone, start, end, filters, nodes);
                float length = 0;
                Vector3 previous = start;
                for (int i = 0; i < result.NodeCount; i++)
                {
                    length += Vector3.Distance(previous, nodes[i].Position);
                    previous = nodes[i].Position;
                }

                TestContext.WriteLine($"  {label} filter={DescribeFilter(filters)} status={result.Status} " +
                    $"nodes={result.NodeCount} length={length:0}");

                for (int i = 0; i < result.NodeCount; i++)
                {
                    WrappedPathfindingNode node = nodes[i];
                    if ((node.Flags & EDtPolyFlags.AnyDoor) == 0)
                        continue;
                    GameKeepDoor nearest = doors
                        .OrderBy(door => Vector2.Distance(new(door.X, door.Y), new(node.Position.X, node.Position.Y)))
                        .FirstOrDefault();
                    float distance = nearest == null
                        ? float.NaN
                        : Vector2.Distance(new(nearest.X, nearest.Y), new(node.Position.X, node.Position.Y));
                    TestContext.WriteLine($"    door-node pos={node.Position.X:0},{node.Position.Y:0},{node.Position.Z:0} " +
                        $"flags={node.Flags} nearestDoor={nearest?.DoorId} distance={distance:0}");
                }

                foreach (Vector3 proximity in proximityPoints)
                {
                    List<string> hits = new();
                    for (int i = 0; i < result.NodeCount; i++)
                    {
                        Vector3 point = nodes[i].Position;
                        float distance = Vector3.Distance(point, proximity);
                        if (distance <= 300)
                            hits.Add($"{i}:{point.X:0},{point.Y:0},{point.Z:0}:{distance:0}");
                    }
                    TestContext.WriteLine($"    within300 of {proximity.X},{proximity.Y},{proximity.Z}: " +
                        (hits.Count == 0 ? "none" : string.Join(" ", hits)));
                }
            }
        }

        // Owner 2026-12-05: the navmesh flags alone do not explain Caer Sursbrooke. 14078603 is not
        // registered in the navmesh (its postern owns the shared polygons), yet the NoPathFound to the
        // lord stopped when 14078603 fell. The bot's own door-aware view (AutonomousBattlegroundDoors.
        // DoorAwareNavigation: DoorLineBlocks on every segment, the door-node rule and the all-door
        // avoidance retry) reads the live door state, so it is run here as the bots run it.
        private static readonly Type DoorsType = typeof(AutonomousBattlegroundDoors);

        private static readonly EDtPolyFlags[] BotDoorAvoidanceFilters =
            [EDtPolyFlags.All ^ EDtPolyFlags.Disabled, EDtPolyFlags.Door | EDtPolyFlags.BlockingDoor];

        private static System.Collections.IDictionary DoorCache(Type owner, string name)
        {
            FieldInfo field = owner.GetField(name, BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"{owner.Name}.{name} was not found");
            return (System.Collections.IDictionary)field.GetValue(null);
        }

        private static Type DoorAwareType()
        {
            Type type = DoorsType.GetNestedType("DoorAwareNavigation", BindingFlags.NonPublic);
            Assert.That(type, Is.Not.Null, "AutonomousBattlegroundDoors.DoorAwareNavigation was not found");
            return type;
        }

        private static void ClearDoorCaches()
        {
            foreach (string name in new[] { "KeepsByRegion", "AllKeepsByRegion", "AttackDoorsByRegion", "KeepDoorsByKeep" })
                DoorCache(DoorsType, name).Clear();
            DoorCache(DoorAwareType(), "DoorsByRegion").Clear();
        }

        // The keep manager is not started in this fixture: the door caches are seeded with the
        // simulated keep so the real code reads exactly these doors and states.
        private static void SeedDoorCaches(GameKeep keep, ushort regionId)
        {
            ClearDoorCaches();
            GameKeepDoor[] doors = keep.Doors.Values.ToArray();
            DoorCache(DoorsType, "KeepsByRegion")[regionId] = keep;
            DoorCache(DoorsType, "AllKeepsByRegion")[regionId] = new AbstractGameKeep[] { keep };
            DoorCache(DoorsType, "AttackDoorsByRegion")[regionId] = doors;
            DoorCache(DoorsType, "KeepDoorsByKeep")[(int)keep.KeepID] = doors;
            DoorCache(DoorAwareType(), "DoorsByRegion")[regionId] = doors;
        }

        private GameKeep BuildKeep(KeepRow row)
        {
            var keep = new GameKeep
            {
                DBKeep = new DbKeep
                {
                    KeepID = row.KeepId,
                    Name = row.Name,
                    Region = row.Region,
                    X = row.X,
                    Y = row.Y,
                    Z = row.Z,
                    Realm = (byte)row.Realm
                }
            };
            foreach (GameKeepDoor door in _registered)
                keep.Doors.Add(door.DoorId.ToString(), door);
            return keep;
        }

        private static Mover NewMover(Region region, eRealm realm, Vector3 position)
        {
            var mover = (Mover)RuntimeHelpers.GetUninitializedObject(typeof(Mover));
            mover.CurrentRegion = region;
            mover.Realm = realm;
            mover.X = (int)position.X;
            mover.Y = (int)position.Y;
            mover.Z = (int)position.Z;
            // GameNPC.Brain reads m_brains, which an uninitialized object leaves null.
            FieldInfo brains = typeof(GameNPC).GetField("m_brains", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(brains, Is.Not.Null, "GameNPC.m_brains was not found");
            brains.SetValue(mover, new System.Collections.ArrayList());
            return mover;
        }

        private static int FrontierMatchRadius()
        {
            FieldInfo field = DoorsType.GetField("FrontierDoorMatchRadius", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, "AutonomousBattlegroundDoors.FrontierDoorMatchRadius was not found");
            return (int)field.GetRawConstantValue();
        }

        private static bool DoorLineBlocks(GameLiving actor, AbstractGameKeep keep, Vector3 from, Vector3 to,
            int matchRadius, GameKeepDoor door)
        {
            MethodInfo method = DoorsType.GetMethod("DoorLineBlocks", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "AutonomousBattlegroundDoors.DoorLineBlocks was not found");
            return (bool)method.Invoke(null, new object[] { actor, keep, from, to, false, matchRadius, new[] { door } });
        }

        private static float SegmentDistance(GameKeepDoor door, Vector3 from, Vector3 to, out float zAtClosest)
        {
            Vector2 a = new(from.X, from.Y), b = new(to.X, to.Y), p = new(door.X, door.Y);
            Vector2 ab = b - a;
            float t = ab.LengthSquared() <= 0 ? 0 : Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1);
            zAtClosest = from.Z + t * (to.Z - from.Z);
            return Vector2.Distance(p, a + t * ab);
        }

        private static void ExplainBotRejections(string label, Mover mover, GameKeep keep, int matchRadius,
            PathfindingResult result, WrappedPathfindingNode[] nodes)
        {
            GameKeepDoor[] doors = keep.Doors.Values.ToArray();
            int count = Math.Min(result.NodeCount, nodes.Length);
            TestContext.WriteLine($"    {label}: status={result.Status} nodes={result.NodeCount}");
            for (int i = 0; i < count; i++)
            {
                Vector3 point = nodes[i].Position;
                TestContext.WriteLine($"      node {i}: {point.X:0},{point.Y:0},{point.Z:0} flags={nodes[i].Flags}");
            }
            for (int i = 1; i < count; i++)
            {
                foreach (GameKeepDoor door in doors)
                {
                    if (!DoorLineBlocks(mover, keep, nodes[i - 1].Position, nodes[i].Position, matchRadius, door))
                        continue;
                    float distance = SegmentDistance(door, nodes[i - 1].Position, nodes[i].Position, out float z);
                    TestContext.WriteLine($"      LINE-BLOCK segment {i - 1}->{i} door={door.DoorId} postern={door.IsPostern} " +
                        $"state={door.State} radius={AutonomousBattlegroundDoors.DoorMatchRadius(matchRadius, door.DoorId % 100)} " +
                        $"distance={distance:0} zGap={Math.Abs(z - door.Z):0}");
                }
            }
            for (int i = 0; i < count; i++)
            {
                WrappedPathfindingNode node = nodes[i];
                if ((node.Flags & EDtPolyFlags.AnyDoor) == 0)
                    continue;
                GameKeepDoor nearest = null;
                float best = float.MaxValue;
                foreach (GameKeepDoor door in doors)
                {
                    float distance = Vector2.Distance(new(door.X, door.Y), new(node.Position.X, node.Position.Y));
                    int radius = AutonomousBattlegroundDoors.DoorMatchRadius(matchRadius, door.DoorId % 100);
                    if (distance > radius || distance >= best) continue;
                    best = distance;
                    nearest = door;
                }
                bool passable = nearest == null
                    ? AutonomousBattlegroundDoors.IsPassableDoorNode(true, keep, node.Position, false, false)
                    : AutonomousBattlegroundDoors.IsPassableDoorNode(true, keep, node.Position, true,
                        AutonomousBattlegroundDoors.DoorIsPassable(mover.Realm, nearest.Realm, nearest.IsAttackableDoor,
                            nearest.IsAlive, nearest.State == eDoorState.Open));
                TestContext.WriteLine($"      DOOR-NODE {i}: flags={node.Flags} matchedDoor={nearest?.DoorId.ToString() ?? "none"} " +
                    $"distance={(nearest == null ? "-" : best.ToString("0"))} passable={passable}");
            }
        }

        private void RunBotView(Zone zone, Region region, KeepRow keepRow, Vector3 start, Vector3 end)
        {
            IPathfindingMgr nav = PathfindingProvider.Instance;
            GameKeep keep = BuildKeep(keepRow);
            SeedDoorCaches(keep, region.ID);
            eRealm attacker = keepRow.Realm == eRealm.Midgard ? eRealm.Albion : eRealm.Midgard;
            Mover mover = NewMover(region, attacker, start);
            int matchRadius = FrontierMatchRadius();

            var view = (IPathfindingMgr)Activator.CreateInstance(DoorAwareType(),
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new object[] { nav, mover, region, keep }, null);
            var botNodes = new WrappedPathfindingNode[512];
            PathfindingResult botResult = view.GetPathStraight(zone, start, end, nav.DefaultFilters, botNodes);
            TestContext.WriteLine($"  BOT VIEW start={start.X},{start.Y},{start.Z} attacker={attacker} " +
                $"status={botResult.Status} nodes={botResult.NodeCount}");

            var raw = new WrappedPathfindingNode[512];
            PathfindingResult rawResult = nav.GetPathStraight(zone, start, end, nav.DefaultFilters, raw);
            ExplainBotRejections("raw default path as the bot judges it", mover, keep, matchRadius, rawResult, raw);

            var avoid = new WrappedPathfindingNode[512];
            PathfindingResult avoidResult = nav.GetPathStraight(zone, start, end, BotDoorAvoidanceFilters, avoid);
            ExplainBotRejections("bot retry without any door polygon", mover, keep, matchRadius, avoidResult, avoid);
        }

        [Test]
        public void DunNGedCourtyardToLord()
        {
            KeepRow keep = ReadKeep(103);
            List<DoorRow> doors = ReadDoors(keep);
            Zone zone = ZoneOf(_region200, new Vector3(397005, 399681, 4381));
            var starts = new[]
            {
                new Vector3(397005, 399681, 4381),
                new Vector3(397580, 399696, 4330)
            };
            var end = new Vector3(396405, 399742, 5545);
            int[] openAtBoot = { 212006301, 212006302 };
            var scenarios = new[]
            {
                new Scenario("a: 01+02 open, 03-06 closed", Array.Empty<int>()),
                new Scenario("b: + 04 tower-to-wall open", new[] { 212006304 }),
                new Scenario("c: + 06 tower-to-wall open", new[] { 212006306 }),
                new Scenario("d: + 04 and 06 open", new[] { 212006304, 212006306 }),
                new Scenario("e: + 03/05 posterns open, 04/06 closed", new[] { 212006303, 212006305 })
            };
            var proximity = new List<Vector3>
            {
                new(396360, 400137, 4744),
                new(396359, 399353, 4744),
                new(396241, 399457, 5157)
            };

            TestContext.WriteLine($"keep={keep.KeepId} {keep.Name} region={keep.Region} zone={zone.ID} " +
                $"doors={doors.Count} starts={string.Join(" / ", starts)} end={end}");
            foreach (Scenario scenario in scenarios)
            {
                RearmZone(zone);
                RegisterDoors(_region200, doors, openAtBoot.ToHashSet());
                foreach (GameKeepDoor door in _registered)
                    door.State = scenario.Open.Contains(door.DoorId) || openAtBoot.Contains(door.DoorId)
                        ? eDoorState.Open : eDoorState.Closed;

                TestContext.WriteLine($"scenario {scenario.Name}");
                PrintDoorSummary(PathfindingProvider.Instance, zone, _registered
                    .Where(door => door.DoorId is 212006303 or 212006304 or 212006305 or 212006306));
                foreach (Vector3 start in starts)
                {
                    RunPath(PathfindingProvider.Instance, zone, start, end, _registered, proximity,
                        $"start={start.X},{start.Y},{start.Z}");
                    RunBotView(zone, _region200, keep, start, end);
                }
            }
        }

        [Test]
        public void CaerSursbrookeCourtyardToLord()
        {
            KeepRow keep = ReadKeep(54);
            List<DoorRow> doors = ReadDoors(keep);
            Zone zone = ZoneOf(_region1, new Vector3(581530, 366662, 5930));
            var start = new Vector3(581530, 366662, 5930);
            var end = new Vector3(581832, 364808, 6697);
            int[] openAtBoot = { 14078601, 14078602 };
            var scenarios = new[]
            {
                new Scenario("a: 01+02 open, 03 and 04 closed", Array.Empty<int>()),
                new Scenario("b: + 03 tower-to-wall open", new[] { 14078603 }),
                new Scenario("c: + 04 postern open", new[] { 14078604 })
            };
            var proximity = new List<Vector3>
            {
                new(581863, 365581, 6250),
                new(581857, 365646, 6234)
            };

            TestContext.WriteLine($"keep={keep.KeepId} {keep.Name} region={keep.Region} zone={zone.ID} " +
                $"doors={doors.Count} start={start} end={end}");
            foreach (Scenario scenario in scenarios)
            {
                RearmZone(zone);
                RegisterDoors(_region1, doors, openAtBoot.ToHashSet());
                foreach (GameKeepDoor door in _registered)
                    door.State = scenario.Open.Contains(door.DoorId) || openAtBoot.Contains(door.DoorId)
                        ? eDoorState.Open : eDoorState.Closed;

                TestContext.WriteLine($"scenario {scenario.Name}");
                PrintDoorSummary(PathfindingProvider.Instance, zone, _registered
                    .Where(door => door.DoorId is 14078603 or 14078604));
                RunPath(PathfindingProvider.Instance, zone, start, end, _registered, proximity,
                    $"start={start.X},{start.Y},{start.Z}");
                RunBotView(zone, _region1, keep, start, end);
            }
        }
    }
}
