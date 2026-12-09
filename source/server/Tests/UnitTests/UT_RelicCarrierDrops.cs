using System.Runtime.CompilerServices;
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
        [Test]
        public void BotCarrierIsHookedOnDeathOnly()
        {
            var bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            Assert.That(GameRelic.CarrierEventsFor(bot), Is.EqualTo(new DOLEvent[] { GameLivingEvent.Dying }));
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
