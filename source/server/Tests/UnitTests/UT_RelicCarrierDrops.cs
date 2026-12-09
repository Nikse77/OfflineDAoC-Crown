using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-09: "la reliquia deve cadere alla morte del portatore". A bot carrier gets the death hook (the player
    /// events threw on it and left the relic on a dead bot); a player keeps every hook.
    /// </summary>
    [TestFixture]
    public class UT_RelicCarrierDrops
    {
        // A GameBot or GamePlayer needs GameObject's static setup, which reads the database: a test double serves it.
        private sealed class TestServer : GameServer
        {
            public IObjectDatabase TestDatabase;
            protected override IObjectDatabase DataBaseImpl => TestDatabase;
        }

        private GameServer _previousServer;

        [SetUp]
        public void SetUp()
        {
            _previousServer = GameServer.Instance;
            var server = (TestServer)RuntimeHelpers.GetUninitializedObject(typeof(TestServer));
            server.TestDatabase = DispatchProxy.Create<IObjectDatabase, UT_UnobservedConcentration.EmptyReads>();
            GameServer.LoadTestDouble(server);
        }

        [TearDown]
        public void TearDown() => GameServer.LoadTestDouble(_previousServer);

        [Test]
        public void BotCarrierIsHookedOnDeathWithoutPlayerEvents()
        {
            var bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            DOLEvent[] hooked = GameRelic.CarrierEventsFor(bot);
            Assert.That(hooked, Does.Contain(GameLivingEvent.Dying));
            // The player-only events, which threw on a bot, are left out.
            Assert.That(hooked, Has.None.InstanceOf<GamePlayerEvent>());
        }

        [Test]
        public void PlayerCarrierKeepsEveryHook()
        {
            var player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            Assert.That(GameRelic.CarrierEventsFor(player), Is.EquivalentTo(new DOLEvent[]
            {
                GamePlayerEvent.Quit, GameLivingEvent.Dying, GamePlayerEvent.StealthStateChanged,
                GamePlayerEvent.Linkdeath, PlayerInventoryEvent.ItemDropped
            }));
        }

        // Owner 2026-12-09: a real player's packets were looked up as an IGamePlayer, which GamePlayer is not; the glow sent by
        // the carrier timer threw and the timer service removed the bot carrier from the world.
        private sealed class TestPlayer : GamePlayer
        {
            public TestPlayer() : base(null, null) { } // never run: the test builds it uninitialized
            public IPacketLib TestOut;
            public override IPacketLib Out => TestOut;
        }

        [Test]
        public void ARealPlayerGetsItsOwnPackets()
        {
            var player = (TestPlayer)RuntimeHelpers.GetUninitializedObject(typeof(TestPlayer));
            player.TestOut = DispatchProxy.Create<IPacketLib, UT_UnobservedConcentration.EmptyReads>();
            Assert.That(GameRelic.OutputOf(player), Is.SameAs(player.TestOut));
            Assert.That(GameRelic.OutputOf(null), Is.Null);
        }

        [Test]
        public void ARealPlayerHasAnInventoryForTheRelic()
        {
            var player = (TestPlayer)RuntimeHelpers.GetUninitializedObject(typeof(TestPlayer));
            player.Inventory = DispatchProxy.Create<IGameInventory, UT_UnobservedConcentration.EmptyReads>();
            Assert.That(GameRelic.InventoryOf(player), Is.Not.Null.And.SameAs(player.Inventory));
            Assert.That(GameRelic.InventoryOf(null), Is.Null);
        }

        // Owner 2026-12-09: a bot carrier out of the world for its own move (the porter) keeps the relic.
        [TestCase(true, true, false, false, false)]
        [TestCase(false, true, false, false, true)]
        [TestCase(true, true, true, false, true)]
        [TestCase(true, false, false, false, true)]
        [TestCase(true, false, false, true, false)]
        [TestCase(false, false, false, true, true)]
        public void CarrierLostOnDeathStealthOrLeavingTheWorld(bool alive, bool active, bool stealthed, bool moving, bool lost) =>
            Assert.That(GameRelic.CarrierLost(alive, active, stealthed, moving), Is.EqualTo(lost));

        [Test]
        public void NoCarrierNoHook() => Assert.That(GameRelic.CarrierEventsFor(null), Is.Empty);
    }
}
