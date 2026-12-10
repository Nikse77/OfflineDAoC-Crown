using System.Reflection;
using DOL.GS;
using DOL.GS.ServerProperties;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-11: hidden combat-text lines sent to the client (@@DMG D/T/H/G). The tests cover the pure formatting
    /// and decision parts; the damage/heal hooks themselves are not exercised here.
    /// </summary>
    [TestFixture]
    public class UT_CombatTextLines
    {
        [TestCase('D', 1, false, "@@DMG D 1")]
        [TestCase('D', 250, true, "@@DMG D 250 c")]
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

        [Test]
        public void TheToggleIsOnByDefault()
        {
            var field = typeof(CombatTextLines).GetField(nameof(CombatTextLines.ENABLED));
            var attribute = field?.GetCustomAttribute<ServerPropertyAttribute>();
            Assert.That(attribute?.DefaultValue, Is.EqualTo(true),
                "owner 2026-12-11: the hidden combat-text lines are on unless the server property says otherwise");
        }
    }
}
