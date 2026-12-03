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

        [TestCase(true, true, false, false, true)]
        [TestCase(true, false, true, false, true)]
        [TestCase(true, false, false, true, true)]
        [TestCase(true, false, false, false, false)]
        [TestCase(false, true, true, true, false)]
        public void OnlyTheNecromancerServantsFightIsCoupled(bool necromancerServant, bool petInCombat,
            bool petAttacking, bool petHasEnemyTarget, bool expected) =>
            Assert.That(BotPetState.NecromancerServantIsFighting(necromancerServant, petInCombat,
                petAttacking, petHasEnemyTarget), Is.EqualTo(expected));

        [TestCase(true, true, false, false, true, true, true)]    // living enemy in the servant's region
        [TestCase(false, true, false, false, true, true, false)]  // dead
        [TestCase(true, false, false, false, true, true, false)]  // inactive
        [TestCase(true, true, true, false, true, true, false)]    // the servant itself (self-buff)
        [TestCase(true, true, false, true, true, true, false)]    // its owner
        [TestCase(true, true, false, false, false, true, false)]  // another region
        [TestCase(true, true, false, false, true, false, false)]  // friendly or otherwise not attackable
        public void OnlyALivingEnemyTargetOfTheServantIsAFight(bool alive, bool active, bool self, bool owner,
            bool sameRegion, bool allowedToAttack, bool expected) =>
            Assert.That(BotPetState.IsServantEnemyTarget(alive, active, self, owner, sameRegion,
                allowedToAttack), Is.EqualTo(expected));
    }
}
