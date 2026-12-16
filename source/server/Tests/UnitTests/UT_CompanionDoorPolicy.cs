using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-16: companions and their pets never use harmful magic on doors.</summary>
    [TestFixture]
    public class UT_CompanionDoorPolicy
    {
        [TestCase(true, false, false, true, true)]   // /spawn or /raid helper
        [TestCase(false, false, true, true, true)]   // non-temporary player-led companion
        [TestCase(false, true, true, false, true)]   // autonomous bot recruited into a player's group
        [TestCase(false, false, false, true, true)]  // owner-created bot outside a player-led group
        [TestCase(false, true, false, false, false)] // independent autonomous world bot
        [TestCase(false, false, false, false, false)] // NPC / no player owner
        public void OnlyPlayerControlledBotsCountAsCompanions(bool temporaryHelper, bool autonomous, bool playerLed, bool hasOwner, bool expected) =>
            Assert.That(CompanionDoorPolicy.IsCompanion(temporaryHelper, autonomous, playerLed, hasOwner), Is.EqualTo(expected));

        [TestCase(true, true, true, true)]
        [TestCase(true, true, false, false)]
        [TestCase(true, false, true, false)]
        [TestCase(false, true, true, false)]
        [TestCase(false, false, true, false)]
        public void OnlyAHarmfulSpellOfACompanionOnADoorIsBlocked(bool companion, bool harmfulSpell, bool targetIsDoor, bool expected) =>
            Assert.That(CompanionDoorPolicy.NeverCastsHarmfulSpellAtDoor(companion, harmfulSpell, targetIsDoor), Is.EqualTo(expected));
    }
}
