using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.Events;
using DOL.GS;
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

        [Test]
        public void NoCarrierNoHook() => Assert.That(GameRelic.CarrierEventsFor(null), Is.Empty);
    }
}
