using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-02: the duel system now accepts a bot as a participant. A GameBot
    /// implements IControlledBrain for its native pet surface, but it is itself a duel partner and
    /// must not be resolved to its owner.</summary>
    [TestFixture]
    public class UT_GameDuel
    {
        [Test]
        public void PartnerIsTheOtherParticipant()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GamePlayer other = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));

            GameDuel playerDuel = new(player, other);
            Assert.That(playerDuel.GetPartnerOf(player), Is.SameAs(other));
            Assert.That(playerDuel.GetPartnerOf(other), Is.SameAs(player));

            GameDuel botDuel = new(player, bot);
            Assert.That(botDuel.GetPartnerOf(player), Is.SameAs(bot));
            Assert.That(botDuel.GetPartnerOf(bot), Is.SameAs(player));
        }

        [Test]
        public void DuelPartnerOfHandlesRealPlayers()
        {
            GamePlayer starter = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GamePlayer target = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameDuel duel = new(starter, target);

            starter.OnDuelStart(duel);
            target.OnDuelStart(duel);

            Assert.Multiple(() =>
            {
                Assert.That(GameDuel.DuelPartnerOf(starter), Is.SameAs(target));
                Assert.That(GameDuel.DuelPartnerOf(target), Is.SameAs(starter));
            });
        }

        [Test]
        public void DuelSideDoesNotResolveABotToItsOwner()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));

            Assert.Multiple(() =>
            {
                Assert.That(GameDuel.SideOf(player), Is.SameAs(player));
                Assert.That(GameDuel.SideOf(bot), Is.SameAs(bot));
            });
        }

        [Test]
        public void DuelPartnersAreAllowedInBothDirections()
        {
            GamePlayer starter = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GamePlayer target = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GamePlayer bystander = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));

            GameDuel duel = new(starter, target);
            starter.OnDuelStart(duel);
            target.OnDuelStart(duel);

            Assert.Multiple(() =>
            {
                Assert.That(GameDuel.AreDuelPartners(starter, target), Is.True);
                Assert.That(GameDuel.AreDuelPartners(target, starter), Is.True);
                Assert.That(GameDuel.AreDuelPartners(starter, bystander), Is.False);
            });
        }
    }
}
