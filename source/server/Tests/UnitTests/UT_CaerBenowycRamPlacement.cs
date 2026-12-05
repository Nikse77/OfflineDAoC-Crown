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
    /// Read-only proof of Caer Benowyc's second-door ram placement against the installed
    /// world: the real Keep/Door rows, the real region 1 navmesh, and the real
    /// AutonomousWorldBotController.SiegeDoor / ChooseSiegePosition code.
    ///
    /// Run explicitly with OFFLINE_DAOC_NAV_ROOT pointing at the installed runtime/server
    /// folder (the one that contains lib/Detour.dll and ..\data\opendaoc.sqlite3.db):
    ///   $env:OFFLINE_DAOC_NAV_ROOT='C:\...\playable\runtime\server'
    ///   dotnet test Tests/Tests.csproj --filter "FullyQualifiedName~UT_CaerBenowycRamPlacement"
    /// The server must be stopped while the tests run.
    /// </summary>
    [TestFixture, Explicit("Read-only installed Caer Benowyc ram placement"), NonParallelizable]
    public class UT_CaerBenowycRamPlacement
    {
        private const int KeepId = 50;

        private static readonly IObjectDatabase Empty =
            DispatchProxy.Create<IObjectDatabase, UT_UnobservedConcentration.EmptyReads>();

        private sealed class Server : GameServer
        {
            protected override IObjectDatabase DataBaseImpl => Empty;
        }

        private sealed class SiegeBot : GameBot
        {
            private SiegeBot() : base((OfflineWorldBotRecord)null) { }
            public override eRealm Realm { get; set; }
            public override int X { get; set; }
            public override int Y { get; set; }
            public override int Z { get; set; }
            public override Region CurrentRegion { get; set; }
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
            public override eDoorState State { get; set; } = eDoorState.Closed;
            public bool Alive { get; set; } = true;
            public bool Attackable { get; set; } = true;
            public bool Postern { get; set; }
        }

        private sealed record KeepRow(int KeepId, string Name, int X, int Y, int Z, eRealm Realm, int Level,
            int BaseLevel, ushort Region);
        private sealed record DoorRow(int Id, int X, int Y, int Z, ushort Heading, bool Postern,
            eDoorState State, int Health);

        private string _previousDirectory;
        private GameServer _previousServer;
        private IPathfindingMgr _previousNavigation;
        private readonly List<Zone> _loaded = new();
        private SQLiteConnection _database;
        private Region _region;
        private KeepRow _keep;
        private List<DoorRow> _doors;

        private eRealm AttackerRealm =>
            _keep.Realm == eRealm.Albion ? eRealm.Midgard : eRealm.Albion;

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
            // Keep the planning view away from the real world loader: the test supplies its
            // own keep and starts inside the courtyard, so no passable-door list is needed.
            typeof(GameServer).GetField("m_keepManager", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.SetValue(GameServer.Instance, new DefaultKeepManager());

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
            _region = UT_AuditedDungeonInstalledMesh.BuildRegion(_database, 1, _loaded);
            PathfindingProvider.SetPathfindingMgr(PathfindingProvider.LocalPathfindingMgr);
            _keep = ReadKeep(KeepId);
            _doors = ReadDoors(_keep);
        }

        [OneTimeTearDown]
        public void RestoreWorld()
        {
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
            command.CommandText = "select Name,X,Y,Z,Realm,Level,BaseLevel,Region from [Keep] where KeepID=@id";
            command.Parameters.AddWithValue("@id", keepId);
            using var reader = command.ExecuteReader();
            Assert.That(reader.Read(), Is.True, $"keep {keepId} row is missing");
            return new KeepRow(keepId, reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2),
                reader.GetInt32(3), (eRealm)reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6),
                (ushort)reader.GetInt32(7));
        }

        private List<DoorRow> ReadDoors(KeepRow keep)
        {
            using var command = _database.CreateCommand();
            command.CommandText = "select InternalID,X,Y,Z,Heading,IsPostern,State,Health from Door " +
                "where abs(X-@x)<2000 and abs(Y-@y)<2000 order by InternalID";
            command.Parameters.AddWithValue("@x", keep.X);
            command.Parameters.AddWithValue("@y", keep.Y);
            using var reader = command.ExecuteReader();
            var doors = new List<DoorRow>();
            while (reader.Read())
                doors.Add(new DoorRow(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3),
                    (ushort)reader.GetInt32(4), reader.GetInt32(5) != 0, (eDoorState)reader.GetInt32(6),
                    reader.GetInt32(7)));
            return doors;
        }

        private GameKeep BuildKeep() => BuildKeep(_keep, _doors);

        private GameKeep BuildKeep(KeepRow keepRow, List<DoorRow> doors)
        {
            var keep = new GameKeep
            {
                DBKeep = new DbKeep
                {
                    KeepID = keepRow.KeepId,
                    Name = keepRow.Name,
                    Region = keepRow.Region,
                    X = keepRow.X,
                    Y = keepRow.Y,
                    Z = keepRow.Z,
                    Realm = (byte)keepRow.Realm,
                    Level = (byte)keepRow.Level,
                    BaseLevel = (byte)keepRow.BaseLevel
                }
            };

            foreach (DoorRow row in doors)
            {
                keep.Doors.Add(row.Id.ToString(), new TestDoor
                {
                    CurrentRegion = _region,
                    DoorId = row.Id,
                    X = row.X,
                    Y = row.Y,
                    Z = row.Z,
                    Heading = row.Heading,
                    Postern = row.Postern,
                    Attackable = !row.Postern,
                    Alive = true,
                    State = row.State
                });
            }

            return keep;
        }

        private Vector3 ReadGuardLord(KeepRow keep)
        {
            using var command = _database.CreateCommand();
            command.CommandText = "select X,Y,Z from Mob where Region=@region and ClassType like '%GuardLord%' " +
                "and abs(X-@x)<2500 and abs(Y-@y)<2500 order by Level desc limit 1";
            command.Parameters.AddWithValue("@region", keep.Region);
            command.Parameters.AddWithValue("@x", keep.X);
            command.Parameters.AddWithValue("@y", keep.Y);
            using var reader = command.ExecuteReader();
            Assert.That(reader.Read(), Is.True, "keep GuardLord row is missing");
            return new Vector3(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
        }

        private static SiegeBot NewBot(Region region, eRealm realm, Vector3 position)
        {
            var bot = (SiegeBot)RuntimeHelpers.GetUninitializedObject(typeof(SiegeBot));
            bot.CurrentRegion = region;
            bot.Realm = realm;
            bot.X = (int)position.X;
            bot.Y = (int)position.Y;
            bot.Z = (int)position.Z;
            return bot;
        }

        private static GameKeepDoor SelectSiegeDoor(GameBot bot, AbstractGameKeep keep)
        {
            MethodInfo method = typeof(AutonomousWorldBotController).GetMethod("SiegeDoor",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "AutonomousWorldBotController.SiegeDoor was not found");
            return (GameKeepDoor)method.Invoke(null, new object[] { bot, keep });
        }

        private static Vector3? ChooseSiegePosition(GameBot bot, GameLiving target, AbstractGameKeep keep,
            out string reason)
        {
            MethodInfo method = typeof(AutonomousWorldBotController).GetMethod("ChooseSiegePosition",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "AutonomousWorldBotController.ChooseSiegePosition was not found");
            object[] arguments =
            {
                bot, target, BotSiegeKind.Ram, Array.Empty<GameSiegeWeapon>(), keep, null
            };
            var spot = (Vector3?)method.Invoke(null, arguments);
            reason = arguments[5] as string;
            return spot;
        }

        private static bool ShieldsLord(AbstractGameKeep keep, GameKeepDoor door)
        {
            MethodInfo method = typeof(AutonomousWorldBotController).GetMethod("ShieldsLord",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "AutonomousWorldBotController.ShieldsLord was not found");
            return (bool)method.Invoke(null, new object[] { keep, door });
        }

        [Test]
        public void InstalledRowsDescribeTheGateTheSecondDoorAndThePosternPair()
        {
            Assert.That(_doors, Has.Count.EqualTo(4), "Caer Benowyc should have four door rows");
            Assert.That(_doors.Select(door => door.Id),
                Is.EquivalentTo(new[] { 15110601, 15110602, 15110603, 15110604 }));

            DoorRow gate = _doors.Single(door => door.Id == 15110601);
            DoorRow second = _doors.Single(door => door.Id == 15110602);
            DoorRow posternHalf = _doors.Single(door => door.Id == 15110603);
            DoorRow postern = _doors.Single(door => door.Id == 15110604);

            Assert.That(postern.Postern, Is.True, "15110604 is the flagged postern");
            Assert.That(posternHalf.Postern, Is.False, "15110603 is the unflagged postern half");
            Assert.That(Vector2.Distance(new(posternHalf.X, posternHalf.Y), new(postern.X, postern.Y)),
                Is.LessThan(200f), "the two postern leaves stand together");
            Assert.That(Vector2.Distance(new(second.X, second.Y), new(_keep.X, _keep.Y)),
                Is.LessThan(Vector2.Distance(new(gate.X, gate.Y), new(_keep.X, _keep.Y))),
                "15110602 is the inner keep door, not the outer gate");

            TestContext.WriteLine($"keep={_keep.Name} x={_keep.X} y={_keep.Y} z={_keep.Z} realm={_keep.Realm}");
            foreach (DoorRow door in _doors)
                TestContext.WriteLine($"door={door.Id} x={door.X} y={door.Y} z={door.Z} " +
                    $"heading={door.Heading} postern={door.Postern} state={door.State} health={door.Health}");
        }

        [Test]
        public void ClosedOuterGateIsTheFirstRamTarget()
        {
            GameKeep keep = BuildKeep();
            foreach (GameKeepDoor door in keep.Doors.Values)
                door.State = eDoorState.Closed;

            SiegeBot bot = NewBot(_region, AttackerRealm, new Vector3(_keep.X, _keep.Y, _keep.Z));
            GameKeepDoor picked = SelectSiegeDoor(bot, keep);

            Assert.That(picked.DoorId, Is.EqualTo(15110601),
                "the outer gate is the first door a ram must break");
        }

        [Test]
        public void OpenOuterGateMakesTheSecondDoorTheRamTarget()
        {
            GameKeep keep = BuildKeep();
            foreach (GameKeepDoor door in keep.Doors.Values)
                door.State = eDoorState.Closed;
            keep.Doors["15110601"].State = eDoorState.Open;

            SiegeBot bot = NewBot(_region, AttackerRealm, new Vector3(_keep.X, _keep.Y, _keep.Z));
            GameKeepDoor picked = SelectSiegeDoor(bot, keep);

            Assert.That(picked.DoorId, Is.EqualTo(15110602),
                "after the outer gate falls, the ram must work the inner keep door");
        }

        [Test]
        public void OpenOuterAndSecondDoorsLeaveNoSiegeTarget()
        {
            GameKeep keep = BuildKeep();
            foreach (GameKeepDoor door in keep.Doors.Values)
                door.State = eDoorState.Closed;
            keep.Doors["15110601"].State = eDoorState.Open;
            keep.Doors["15110602"].State = eDoorState.Open;

            SiegeBot bot = NewBot(_region, AttackerRealm, new Vector3(_keep.X, _keep.Y, _keep.Z));
            Assert.That(SelectSiegeDoor(bot, keep), Is.Null,
                "only the unflagged postern half remains at Caer Benowyc");
        }

        [Test]
        public void CaerSursbrookeOpenDoorsLeaveNoSiegeTarget()
        {
            KeepRow keepRow = ReadKeep(54);
            GameKeep keep = BuildKeep(keepRow, ReadDoors(keepRow));
            foreach (GameKeepDoor door in keep.Doors.Values)
                door.State = eDoorState.Closed;
            keep.Doors["14078601"].State = eDoorState.Open;
            keep.Doors["14078602"].State = eDoorState.Open;

            SiegeBot bot = NewBot(_region, AttackerRealm,
                new Vector3(keepRow.X, keepRow.Y, keepRow.Z));
            Assert.That(SelectSiegeDoor(bot, keep), Is.Null,
                "14078603 is a wall door, not a siege target");
        }

        [Test]
        public void ClosedSecondDoorShieldsTheLord()
        {
            GameKeep keep = BuildKeep();
            foreach (GameKeepDoor door in keep.Doors.Values)
                door.State = eDoorState.Closed;
            keep.Doors["15110601"].State = eDoorState.Open;

            Assert.That(ShieldsLord(keep, keep.Doors["15110602"]), Is.True);
            Assert.That(keep.Doors.Values.Any(door => ShieldsLord(keep, door)), Is.True);
        }

        [Test]
        public void OpenOuterAndSecondDoorsLeaveNoDoorShieldingTheLord()
        {
            GameKeep keep = BuildKeep();
            foreach (GameKeepDoor door in keep.Doors.Values)
                door.State = eDoorState.Closed;
            keep.Doors["15110601"].State = eDoorState.Open;
            keep.Doors["15110602"].State = eDoorState.Open;

            Assert.That(ShieldsLord(keep, keep.Doors["15110603"]), Is.False,
                "15110603 is the unflagged postern half beside 15110604");
            Assert.That(ShieldsLord(keep, keep.Doors["15110604"]), Is.False,
                "the flagged postern is never a keep door");
            Assert.That(keep.Doors.Values.Any(door => ShieldsLord(keep, door)), Is.False);
        }

        [Test]
        public void SursbrookeInnerDoorApproachStaysOnTheGateSide()
        {
            KeepRow keepRow = ReadKeep(54);
            GameKeep keep = BuildKeep(keepRow, ReadDoors(keepRow));
            GameKeepDoor gate = keep.Doors["14078601"];
            GameKeepDoor inner = keep.Doors["14078602"];
            var actor = new Vector3(582199, 365639, 6043);

            eRealm attacker = keepRow.Realm == eRealm.Albion ? eRealm.Midgard : eRealm.Albion;
            bool found = AutonomousRvrApproach.TryGateApproach(PathfindingProvider.Instance, _region,
                attacker, actor, new Vector3(keepRow.X, keepRow.Y, keepRow.Z),
                new[] { new Vector3(inner.X, inner.Y, inner.Z) }, out Vector3 point, 0,
                _ => new Vector2(gate.X, gate.Y));

            Assert.That(found, Is.True);
            Assert.That(Vector2.Dot(new(point.X - inner.X, point.Y - inner.Y),
                new Vector2(gate.X - inner.X, gate.Y - inner.Y)), Is.GreaterThan(0f),
                "the approach must be on the outer gate side of 14078602");
        }

        [Test]
        public void BenowycInnerDoorApproachStaysOnTheGateSide()
        {
            GameKeep keep = BuildKeep();
            GameKeepDoor gate = keep.Doors["15110601"];
            GameKeepDoor inner = keep.Doors["15110602"];
            var actor = new Vector3(653350, 345794, 6474);

            bool found = AutonomousRvrApproach.TryGateApproach(PathfindingProvider.Instance, _region,
                AttackerRealm, actor, new Vector3(_keep.X, _keep.Y, _keep.Z),
                new[] { new Vector3(inner.X, inner.Y, inner.Z) }, out Vector3 point, 0,
                _ => new Vector2(gate.X, gate.Y));

            Assert.That(found, Is.True);
            Assert.That(Vector2.Dot(new(point.X - inner.X, point.Y - inner.Y),
                new Vector2(gate.X - inner.X, gate.Y - inner.Y)), Is.GreaterThan(0f),
                "the approach must be on the outer gate side of 15110602");
        }

        [Test]
        public void CourtyardRouteToTheLordIgnoresTheUnflaggedPosternHalf()
        {
            GameKeep keep = BuildKeep();
            foreach (GameKeepDoor door in keep.Doors.Values)
                door.State = eDoorState.Closed;
            GameKeepDoor gate = keep.Doors["15110601"];
            GameKeepDoor second = keep.Doors["15110602"];
            gate.State = eDoorState.Open;
            second.State = eDoorState.Open;

            Vector3 lord = ReadGuardLord(_keep);
            var approach = new AutonomousKeepApproachNavigation(PathfindingProvider.Instance,
                new[] { new Vector3(gate.X, gate.Y, gate.Z), new Vector3(second.X, second.Y, second.Z) });
            Zone zone = _region.GetZone((int)lord.X, (int)lord.Y);
            Assert.That(zone, Is.Not.Null);
            Vector3? floor = approach.GetClosestPoint(zone, lord, 48, 48, 256, approach.DefaultFilters);
            Assert.That(floor.HasValue, Is.True, $"no lord floor at {lord}");

            var start = new Vector3(653350, 345794, 6474);
            Assert.That(AutonomousZoneItinerary.HasCompleteCorridor(approach, zone, start, floor.Value), Is.True,
                "the courtyard must reach the lord without passing the unflagged postern half");
            Assert.That(RvrKeepRoute.TryBuild(_region, approach, AttackerRealm, start, floor.Value, out _), Is.True);
            TestContext.WriteLine($"lord={lord} floor={floor.Value}");
        }

        [Test]
        public void CaerSursbrookeUnflaggedPosternHalfDoesNotShieldTheLord()
        {
            KeepRow keepRow = ReadKeep(54);
            List<DoorRow> doors = ReadDoors(keepRow);
            Assert.That(doors, Has.Count.EqualTo(4));
            GameKeep keep = BuildKeep(keepRow, doors);
            foreach (GameKeepDoor door in keep.Doors.Values)
                door.State = eDoorState.Closed;

            Assert.That(ShieldsLord(keep, keep.Doors["14078603"]), Is.False,
                "14078603 is the unflagged postern half beside 14078604");
            Assert.That(ShieldsLord(keep, keep.Doors["14078602"]), Is.True,
                "the closed inner door still shields the lord");
        }

        [Test]
        public void DunBolgUnflaggedPosternHalvesDoNotShieldTheLord()
        {
            KeepRow keepRow = ReadKeep(102);
            List<DoorRow> doors = ReadDoors(keepRow);
            Assert.That(doors, Has.Count.GreaterThanOrEqualTo(6));
            GameKeep keep = BuildKeep(keepRow, doors);
            foreach (GameKeepDoor door in keep.Doors.Values)
                door.State = eDoorState.Closed;

            Assert.That(ShieldsLord(keep, keep.Doors["212006204"]), Is.False);
            Assert.That(ShieldsLord(keep, keep.Doors["212006206"]), Is.False);
            Assert.That(ShieldsLord(keep, keep.Doors["212006202"]), Is.True);
        }

        [Test]
        public void SecondDoorHasAConnectedRamSpotFromTheCourtyard()
        {
            GameKeep keep = BuildKeep();
            foreach (GameKeepDoor door in keep.Doors.Values)
                door.State = eDoorState.Closed;

            GameKeepDoor gate = keep.Doors["15110601"];
            GameKeepDoor second = keep.Doors["15110602"];
            gate.State = eDoorState.Open;

            SiegeBot bot = NewBot(_region, AttackerRealm, new Vector3(second.X, second.Y, second.Z));
            Vector2 innerPoint = new(second.X, second.Y);
            Vector2 gatePoint = new(gate.X, gate.Y);
            Vector2 towardGate = Vector2.Normalize(gatePoint - innerPoint);

            Vector3? spot = null;
            Vector3 origin = default;
            string reason = null;

            // The first origin is the real group position logged by the 05:18-05:24
            // Caer Benowyc assault (server.log: "... at=653350,345794 targets=\"Keep Door\"").
            // The others walk the same courtyard ramp back toward the outer gate.
            var rawOrigins = new List<Vector3> { new(653350, 345794, second.Z) };
            foreach (int distance in new[] { 400, 600, 800, 1000 })
                rawOrigins.Add(new Vector3(innerPoint.X + towardGate.X * distance,
                    innerPoint.Y + towardGate.Y * distance, second.Z));

            int attempt = 0;
            foreach (Vector3 raw in rawOrigins)
            {
                attempt++;
                Zone zone = _region.GetZone((int)raw.X, (int)raw.Y);
                if (zone == null)
                {
                    TestContext.WriteLine($"courtyard origin {attempt} ({raw}): no zone");
                    continue;
                }

                Vector3? floor = PathfindingProvider.Instance.GetClosestPoint(zone, raw, 96, 96, 512,
                    PathfindingProvider.Instance.DefaultFilters);
                if (!floor.HasValue)
                {
                    TestContext.WriteLine($"courtyard origin {attempt} ({raw}): no floor");
                    continue;
                }

                bot.X = (int)floor.Value.X;
                bot.Y = (int)floor.Value.Y;
                bot.Z = (int)floor.Value.Z;
                spot = ChooseSiegePosition(bot, second, keep, out reason);
                TestContext.WriteLine($"courtyard origin {attempt} ({raw}): floor={floor.Value} " +
                    $"spot={spot} reason=\"{reason}\"");
                if (spot.HasValue)
                {
                    origin = floor.Value;
                    break;
                }
            }

            Assert.That(spot.HasValue, Is.True,
                $"no connected ram spot for Caer Benowyc's second door; last reason: {reason}");

            (int min, int max) = SiegePlacement.Range(BotSiegeKind.Ram);
            float toDoor = Vector2.Distance(new(spot.Value.X, spot.Value.Y), innerPoint);
            Assert.That(toDoor, Is.InRange((float)min, (float)max),
                "the spot must lie inside the heavy ram's real reach");
            Assert.That(Vector2.Dot(new Vector2(spot.Value.X - second.X, spot.Value.Y - second.Y),
                    gatePoint - innerPoint), Is.GreaterThan(0f),
                "the spot must be on the courtyard side, between the gate and the second door");

            IPathfindingMgr approach = AutonomousKeepApproachNavigation.ForRealm(
                PathfindingProvider.Instance, _region, AttackerRealm);
            Zone originZone = _region.GetZone((int)origin.X, (int)origin.Y);
            Assert.That(originZone, Is.Not.Null);
            Assert.That(AutonomousZoneItinerary.HasCompleteCorridor(approach, originZone, origin, spot.Value),
                Is.True, "the route from the courtyard approach to the ram spot must be connected");

            GameSiegeWeapon ram = AutonomousWorldBotController.CreateSiegeWeapon(BotSiegeKind.Ram);
            ram.CurrentRegion = _region;
            ram.X = (int)spot.Value.X;
            ram.Y = (int)spot.Value.Y;
            ram.Z = (int)spot.Value.Z;
            // The test never adds the ram to the world, so align the movement component
            // with the coordinates the production deploy path sets before AddToWorld().
            ((NpcMovementComponent)ram.movementComponent).ForceUpdatePosition();
            TestContext.WriteLine($"range check: distance={ram.GetDistanceTo(second)} " +
                $"attackRange={ram.attackComponent.AttackRange} level={ram.Level} " +
                $"ramRegion={ram.CurrentRegionID} doorRegion={second.CurrentRegionID}");
            Assert.That(AutonomousWorldBotController.InSiegeRange(ram, second), Is.True,
                $"a heavy ram at {spot.Value} cannot reach the second door at {second.X},{second.Y},{second.Z}");
        }
    }
}
