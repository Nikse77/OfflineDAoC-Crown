using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.Keeps;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-05: Caer Benowyc's unflagged postern half 15110603 sits 61 units
    /// from the flagged postern 15110604. It must not keep the frontier lord off-limits.
    /// </summary>
    [TestFixture, NonParallelizable]
    public class UT_ShieldsLord
    {
        private static readonly IObjectDatabase Empty =
            DispatchProxy.Create<IObjectDatabase, UT_UnobservedConcentration.EmptyReads>();

        private sealed class Server : GameServer
        {
            protected override IObjectDatabase DataBaseImpl => Empty;
        }

        private GameServer _previousServer;

        [OneTimeSetUp]
        public void SetUpServer()
        {
            _previousServer = GameServer.Instance;
            GameServer.LoadTestDouble((Server)RuntimeHelpers.GetUninitializedObject(typeof(Server)));
        }

        [OneTimeTearDown]
        public void RestoreServer() => GameServer.LoadTestDouble(_previousServer);

        private sealed class Door : GameKeepDoor
        {
            public override int X { get; set; }
            public override int Y { get; set; }
            public override int Z { get; set; }
            public override bool IsAlive => Alive;
            public override bool IsAttackableDoor => !IsPostern;
            public override bool IsPostern { get; set; }
            public override eDoorState State { get; set; } = eDoorState.Closed;
            public bool Alive { get; set; } = true;
        }

        private sealed class SiegeBot : GameBot
        {
            private SiegeBot() : base((OfflineWorldBotRecord)null) { }
            public override int X { get; set; }
            public override int Y { get; set; }
            public override int Z { get; set; }
        }

        private static bool Shields(GameKeep keep, GameKeepDoor door)
        {
            MethodInfo method = typeof(AutonomousWorldBotController).GetMethod("ShieldsLord",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "AutonomousWorldBotController.ShieldsLord was not found");
            return (bool)method.Invoke(null, new object[] { keep, door });
        }

        private static GameKeepDoor SiegeDoor(GameKeep keep)
        {
            MethodInfo method = typeof(AutonomousWorldBotController).GetMethod("SiegeDoor",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "AutonomousWorldBotController.SiegeDoor was not found");
            var bot = (SiegeBot)RuntimeHelpers.GetUninitializedObject(typeof(SiegeBot));
            bot.X = keep.X;
            bot.Y = keep.Y;
            bot.Z = keep.Z;
            return (GameKeepDoor)method.Invoke(null, new object[] { bot, keep });
        }

        private static GameKeep Benowyc()
        {
            var keep = new GameKeep
            {
                DBKeep = new DbKeep
                {
                    KeepID = 50, Name = "Caer Benowyc", Region = 1,
                    X = 653430, Y = 345890, Z = 6280, Realm = 2, Level = 5, BaseLevel = 50
                }
            };
            Add(keep, 15110601, 652009, 346442, 6346, postern: false);
            Add(keep, 15110602, 653401, 345539, 6474, postern: false);
            Add(keep, 15110603, 653222, 345417, 6682, postern: false);
            Add(keep, 15110604, 653161, 345414, 6666, postern: true);
            return keep;
        }

        private static GameKeep Sursbrooke()
        {
            var keep = new GameKeep
            {
                DBKeep = new DbKeep
                {
                    KeepID = 54, Name = "Caer Sursbrooke", Region = 1,
                    X = 582364, Y = 365512, Z = 5848, Realm = 1, Level = 5, BaseLevel = 50
                }
            };
            Add(keep, 14078601, 582670, 366981, 5914, postern: false);
            Add(keep, 14078602, 582022, 365431, 6042, postern: false);
            Add(keep, 14078603, 581863, 365581, 6250, postern: false);
            Add(keep, 14078604, 581857, 365646, 6234, postern: true);
            return keep;
        }

        private static Door Add(GameKeep keep, int id, int x, int y, int z, bool postern)
        {
            var door = new Door
            {
                DoorId = id, X = x, Y = y, Z = z, IsPostern = postern,
                State = eDoorState.Closed
            };
            keep.Doors.Add(id.ToString(), door);
            return door;
        }

        [Test]
        public void ClosedOuterGateShieldsTheLord()
        {
            GameKeep keep = Benowyc();
            Assert.That(Shields(keep, keep.Doors["15110601"]), Is.True);
            Assert.That(keep.Doors.Values.Any(door => Shields(keep, door)), Is.True);
        }

        [Test]
        public void ClosedInnerDoorShieldsTheLord()
        {
            GameKeep keep = Benowyc();
            keep.Doors["15110601"].State = eDoorState.Open;
            Assert.That(Shields(keep, keep.Doors["15110602"]), Is.True);
        }

        [Test]
        public void UnflaggedPosternHalfDoesNotShieldTheLord()
        {
            GameKeep keep = Benowyc();
            keep.Doors["15110601"].State = eDoorState.Open;
            keep.Doors["15110602"].State = eDoorState.Open;

            Assert.That(Shields(keep, keep.Doors["15110603"]), Is.False);
            Assert.That(keep.Doors.Values.Any(door => Shields(keep, door)), Is.False,
                "with the gate and second door open, only the postern half is left");
        }

        [Test]
        public void FlaggedPosternNeverShieldsTheLord()
        {
            GameKeep keep = Benowyc();
            Assert.That(Shields(keep, keep.Doors["15110604"]), Is.False);
        }

        [Test]
        public void BrokenOrOpenDoorDoesNotShieldTheLord()
        {
            GameKeep keep = Benowyc();
            Door inner = (Door)keep.Doors["15110602"];

            inner.State = eDoorState.Open;
            Assert.That(Shields(keep, inner), Is.False);

            inner.State = eDoorState.Closed;
            inner.Alive = false;
            Assert.That(Shields(keep, inner), Is.False);
        }

        [Test]
        public void SiegeDoorIgnoresTheUnflaggedPosternHalf()
        {
            GameKeep keep = Benowyc();
            Assert.That(SiegeDoor(keep).DoorId, Is.EqualTo(15110601));
            keep.Doors["15110601"].State = eDoorState.Open;
            Assert.That(SiegeDoor(keep).DoorId, Is.EqualTo(15110602));
            keep.Doors["15110602"].State = eDoorState.Open;
            Assert.That(SiegeDoor(keep), Is.Null, "only the wall postern half remains");
        }

        [Test]
        public void SursbrookeSiegeDoorIgnoresItsWallPosternHalf()
        {
            GameKeep keep = Sursbrooke();
            Assert.That(SiegeDoor(keep).DoorId, Is.EqualTo(14078601));
            keep.Doors["14078601"].State = eDoorState.Open;
            Assert.That(SiegeDoor(keep).DoorId, Is.EqualTo(14078602));
            keep.Doors["14078602"].State = eDoorState.Open;
            Assert.That(SiegeDoor(keep), Is.Null, "14078603 is a wall door, not a siege target");
        }
    }
}
