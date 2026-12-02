using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-02: the duel system accepts a bot as a participant. A GameBot is
    /// itself a duel partner and must not be resolved to its human owner; its pets, however, stay
    /// on the bot's side.</summary>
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
        public void ABotWithoutADuelHasNoPartner()
        {
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));

            Assert.That(bot.IsDuelPartner(null), Is.False);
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
        public void DuelSideKeepsACompanionsPetOnTheCompanionSide()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC botPet = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
            GameNPC playerPet = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            SetBrains(bot, null);
            SetBrains(botPet, new ControlledMobBrain(bot) { Body = botPet });
            SetBrains(playerPet, new ControlledMobBrain(player) { Body = playerPet });

            Assert.Multiple(() =>
            {
                Assert.That(GameDuel.SideOf(botPet), Is.SameAs(bot));
                Assert.That(GameDuel.SideOf(playerPet), Is.SameAs(player));
            });
        }

        [Test]
        public void ACompanionsPetIsThePlayersDuelPartner()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC botPet = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
            GameNPC playerPet = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            SetBrains(bot, null);
            SetBrains(botPet, new ControlledMobBrain(bot) { Body = botPet });
            SetBrains(playerPet, new ControlledMobBrain(player) { Body = playerPet });

            GameDuel duel = new(player, bot);
            player.OnDuelStart(duel);

            Assert.Multiple(() =>
            {
                Assert.That(player.IsDuelPartner(botPet), Is.True);
                Assert.That(player.IsDuelPartner(playerPet), Is.False);
            });
        }

        private static void SetBrains(GameNPC npc, object brain)
        {
            typeof(GameNPC).GetField("m_brains", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(npc, new ArrayList());
            typeof(GameNPC).GetField("m_ownBrain", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(npc, brain);
        }

        [Test]
        public void DuelPartnersAreFalseWhenAnActorIsMissing()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));

            Assert.Multiple(() =>
            {
                Assert.That(GameDuel.AreDuelPartners(null, player), Is.False);
                Assert.That(GameDuel.AreDuelPartners(player, null), Is.False);
                Assert.That(GameDuel.AreDuelPartners(null, null), Is.False);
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
