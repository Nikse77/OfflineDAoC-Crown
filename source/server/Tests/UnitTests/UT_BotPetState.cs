using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-02: a bot and its party are not held by an optional pet's fight;
    /// the necromancer's servant is the exception.</summary>
    [TestFixture]
    public class UT_BotPetState
    {
        [TestCase(true, false, true, false, false, false, true)]
        [TestCase(true, true, true, false, false, false, false)]  // necromancer servant stays coupled
        [TestCase(true, false, false, false, false, false, false)]
        [TestCase(true, false, true, true, false, false, false)]  // bot has its own target
        [TestCase(true, false, true, false, true, false, false)]  // bot is in combat
        [TestCase(true, false, true, false, false, true, false)]  // bot is attacking
        [TestCase(false, false, true, false, false, false, false)]
        public void OnlyAnOptionalPetsFightIsIgnored(bool hasPet, bool necromancerServant, bool petHasTarget,
            bool botHasTarget, bool botInCombat, bool botAttacking, bool expected) =>
            Assert.That(BotPetState.IsPetOnlyFight(hasPet, necromancerServant, petHasTarget,
                botHasTarget, botInCombat, botAttacking), Is.EqualTo(expected));
    }
}
