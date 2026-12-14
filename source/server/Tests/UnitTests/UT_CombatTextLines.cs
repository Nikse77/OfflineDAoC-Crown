using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.GS;
using DOL.GS.ServerProperties;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-11: hidden combat-text lines sent to the client (@@DMG D/P/T/H/G/O/I). The tests cover the pure
    /// formatting and decision parts; the damage/heal/negated hooks themselves are not exercised here.
    /// </summary>
    [TestFixture]
    public class UT_CombatTextLines
    {
        [TestCase('D', 1, false, "@@DMG D 1")]
        [TestCase('D', 250, true, "@@DMG D 250 c")]
        [TestCase('P', 1, false, "@@DMG P 1")]
        [TestCase('P', 250, true, "@@DMG P 250 c")]
        [TestCase('T', 1234, false, "@@DMG T 1234")]
        [TestCase('T', 99, true, "@@DMG T 99 c")]
        [TestCase('H', 77, false, "@@DMG H 77")]
        [TestCase('G', 408, false, "@@DMG G 408")]
        public void FormatsTheLine(char kind, int amount, bool critical, string expected) =>
            Assert.That(CombatTextLines.Format(kind, amount, critical), Is.EqualTo(expected));

        [TestCase(true, true, false, 1, true)]    // the player hits another living
        [TestCase(true, false, false, 1, false)]  // a pet or controlled NPC hits: no D line
        [TestCase(true, true, true, 1, false)]    // source == target: no D line
        [TestCase(true, true, false, 0, false)]
        [TestCase(true, true, false, -5, false)]
        [TestCase(false, true, false, 1, false)]  // the toggle is off
        public void DealtDamageOnlyForThePlayerHimself(bool enabled, bool sourceIsPlayer, bool sourceIsTarget, int amount, bool expected) =>
            Assert.That(CombatTextLines.SendsDealtDamage(enabled, sourceIsPlayer, sourceIsTarget, amount), Is.EqualTo(expected));

        [TestCase(true, true, false, 1, true)]    // the player's pet hits another living
        [TestCase(true, false, false, 1, false)]  // no player owns the source: no P line
        [TestCase(true, true, true, 1, false)]    // the pet hits its own owner: no P line
        [TestCase(true, true, false, 0, false)]
        [TestCase(true, true, false, -5, false)]
        [TestCase(false, true, false, 1, false)]
        public void PetDamageOnlyForThePetsPlayerOwner(bool enabled, bool hasPlayerOwner, bool ownerIsTarget, int amount, bool expected) =>
            Assert.That(CombatTextLines.SendsPetDealtDamage(enabled, hasPlayerOwner, ownerIsTarget, amount), Is.EqualTo(expected));

        [TestCase(true, true, 1, true)]
        [TestCase(true, false, 1, false)]         // a living that is not a player
        [TestCase(true, true, 0, false)]
        [TestCase(true, true, -1, false)]
        [TestCase(false, true, 1, false)]
        public void TakenDamageOnlyForAPlayer(bool enabled, bool targetIsPlayer, int amount, bool expected) =>
            Assert.That(CombatTextLines.SendsTakenDamage(enabled, targetIsPlayer, amount), Is.EqualTo(expected));

        [TestCase(true, true, false, 1, true)]
        [TestCase(true, false, false, 1, false)]  // the health went to a non-player
        [TestCase(true, true, true, 1, false)]    // regeneration is not a heal
        [TestCase(true, true, false, 0, false)]
        [TestCase(true, true, false, -3, false)]
        [TestCase(false, true, false, 1, false)]
        public void ReceivedHealOnlyForARealPlayerGain(bool enabled, bool targetIsPlayer, bool regenerated, int healthChanged, bool expected) =>
            Assert.That(CombatTextLines.SendsReceivedHeal(enabled, targetIsPlayer, regenerated, healthChanged), Is.EqualTo(expected));

        [TestCase(true, true, false, false, 1, true)]   // the player heals someone else
        [TestCase(true, true, true, false, 1, false)]   // a self-heal gives only the H line
        [TestCase(true, false, false, false, 1, false)] // a pet's heal gives no G line
        [TestCase(true, true, false, true, 1, false)]   // regeneration is not a heal
        [TestCase(true, true, false, false, 0, false)]
        [TestCase(true, true, false, false, -7, false)]
        [TestCase(false, true, false, false, 1, false)]
        public void GivenHealOnlyForAPlayerHealingAnother(bool enabled, bool sourceIsPlayer, bool sourceIsTarget, bool regenerated, int healthChanged, bool expected) =>
            Assert.That(CombatTextLines.SendsGivenHeal(enabled, sourceIsPlayer, sourceIsTarget, regenerated, healthChanged), Is.EqualTo(expected));

        [TestCase(eAttackResult.Missed, false, "Miss")]
        [TestCase(eAttackResult.Missed, true, "Resist")]
        [TestCase(eAttackResult.Evaded, false, "Evade")]
        [TestCase(eAttackResult.Blocked, false, "Block")]
        [TestCase(eAttackResult.Parried, false, "Parry")]
        [TestCase(eAttackResult.Fumbled, false, "Fumble")]
        [TestCase(eAttackResult.Bodyguarded, false, "Guard")]
        [TestCase(eAttackResult.Phaseshift, false, "Phase")]
        [TestCase(eAttackResult.Grappled, false, "Grapple")]
        [TestCase(eAttackResult.Any, false, null)]
        [TestCase(eAttackResult.HitUnstyled, false, null)]
        [TestCase(eAttackResult.HitStyle, false, null)]
        [TestCase(eAttackResult.NotAllowed_ServerRules, false, null)]
        [TestCase(eAttackResult.NoTarget, false, null)]
        [TestCase(eAttackResult.TargetDead, false, null)]
        [TestCase(eAttackResult.OutOfRange, false, null)]
        [TestCase(eAttackResult.NoValidTarget, false, null)]
        [TestCase(eAttackResult.TargetNotVisible, false, null)]
        public void NegatedOutcomeWords(eAttackResult result, bool spellResisted, string expected) =>
            Assert.That(CombatTextLines.NegatedWord(result, spellResisted), Is.EqualTo(expected));

        [Test]
        public void OnlyTheEightNegatedResultsHaveWords()
        {
            eAttackResult[] withWords = Enum.GetValues<eAttackResult>()
                .Where(result => CombatTextLines.NegatedWord(result, false) != null)
                .ToArray();

            Assert.That(withWords, Is.EquivalentTo(new[]
            {
                eAttackResult.Missed,
                eAttackResult.Evaded,
                eAttackResult.Blocked,
                eAttackResult.Parried,
                eAttackResult.Fumbled,
                eAttackResult.Bodyguarded,
                eAttackResult.Phaseshift,
                eAttackResult.Grappled,
            }));
        }

        [TestCase('O', "Miss", "@@DMG O Miss")]
        [TestCase('O', "Guard", "@@DMG O Guard")]
        [TestCase('I', "Resist", "@@DMG I Resist")]
        [TestCase('I', "Grapple", "@@DMG I Grapple")]
        public void FormatsTheNegatedLine(char kind, string word, string expected) =>
            Assert.That(CombatTextLines.Format(kind, word), Is.EqualTo(expected));

        [TestCase(true, true, false, "Block", true)]
        [TestCase(true, false, false, "Block", false)] // a pet or controlled NPC attacked: no O line
        [TestCase(true, true, true, "Block", false)]   // source == target: no O line
        [TestCase(true, true, false, null, false)]
        [TestCase(false, true, false, "Block", false)]
        public void OutgoingNegatedDecision(bool enabled, bool sourceIsPlayer, bool sourceIsTarget, string word, bool expected) =>
            Assert.That(CombatTextLines.SendsOutgoingNegated(enabled, sourceIsPlayer, sourceIsTarget, word), Is.EqualTo(expected));

        [TestCase(true, true, "Evade", true)]
        [TestCase(true, false, "Evade", false)] // a living that is not a player
        [TestCase(true, true, null, false)]
        [TestCase(false, true, "Evade", false)]
        public void IncomingNegatedDecision(bool enabled, bool targetIsPlayer, string word, bool expected) =>
            Assert.That(CombatTextLines.SendsIncomingNegated(enabled, targetIsPlayer, word), Is.EqualTo(expected));

        [Test]
        public void TheToggleIsOnByDefault()
        {
            var field = typeof(CombatTextLines).GetField(nameof(CombatTextLines.ENABLED));
            var attribute = field?.GetCustomAttribute<ServerPropertyAttribute>();
            Assert.That(attribute?.DefaultValue, Is.EqualTo(true),
                "owner 2026-12-11: the hidden combat-text lines are on unless the server property says otherwise");
        }

        private static void SetBrain(GameNPC npc, IControlledBrain brain)
        {
            typeof(GameNPC).GetField("m_brains", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(npc, new ArrayList());
            typeof(GameNPC).GetField("m_ownBrain", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(npc, brain);
        }

        private static void SetEmptyBrains(GameNPC npc) =>
            typeof(GameNPC).GetField("m_brains", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(npc, new ArrayList());

        private static GameNPC Pet(GameLiving owner)
        {
            var pet = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
            SetBrain(pet, new ControlledMobBrain(owner) { Body = pet });
            return pet;
        }

        [Test]
        public void OnlyThePlayersOwnPetsAreCredited()
        {
            // GameObject's static constructor reads GameServer.Database (quest cache); the empty test server
            // gives it the same empty database a full-suite run has.
            using (new EpicTestServerScope())
            {
                var player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
                var companion = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
                SetEmptyBrains(companion); // GameNPC.Brain reads m_brains when the pet brain's owner is a GameNPC

                GameNPC playerPet = Pet(player);
                GameNPC companionPet = Pet(companion);

                // Bonedancer sub-pets: the commander is itself a pet; the sub-pet's raw owner is the commander.
                GameNPC playerCommander = Pet(player);
                GameNPC playerMinion = Pet(playerCommander);
                GameNPC companionCommander = Pet(companion);
                GameNPC companionMinion = Pet(companionCommander);

                Assert.Multiple(() =>
                {
                    Assert.That(CombatTextLines.PlayerOwnerOfPet(playerPet), Is.SameAs(player), "the player's own pet");
                    Assert.That(CombatTextLines.PlayerOwnerOfPet(playerMinion), Is.SameAs(player),
                        "the player's Bonedancer minion (pet of the player's commander)");
                    Assert.That(CombatTextLines.PlayerOwnerOfPet(companionPet), Is.Null,
                        "a companion bot's pet is not the player's own pet");
                    Assert.That(CombatTextLines.PlayerOwnerOfPet(companionMinion), Is.Null,
                        "a companion bot's Bonedancer minion is not the player's own pet");
                    Assert.That(CombatTextLines.PlayerOwnerOfPet(playerCommander), Is.SameAs(player));
                    Assert.That(CombatTextLines.PlayerOwnerOfPet(companionCommander), Is.Null);
                    Assert.That(CombatTextLines.PlayerOwnerOfPet(companion), Is.Null, "a companion bot is not a pet");
                    Assert.That(CombatTextLines.PlayerOwnerOfPet(player), Is.Null, "a player is not a pet");
                });
            }
        }
    }
}
