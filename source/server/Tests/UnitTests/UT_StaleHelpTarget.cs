using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-14: the dragon raid army "helped" for fifteen minutes against Dagunulf, a target left over from Forest
    /// Sauvage ~350,000 units away in the same region. Only an enemy the fighter really faces is copied, and an autonomous
    /// bot drops an enemy target it no longer faces.
    /// </summary>
    [TestFixture]
    public class UT_StaleHelpTarget
    {
        [TestCase(true, true, 0, true)]
        [TestCase(true, true, AutonomousGroupCombat.HelpFoeRadius, true)]
        [TestCase(true, true, AutonomousGroupCombat.HelpFoeRadius + 1, false)]
        [TestCase(true, true, 349_651, false)]
        [TestCase(true, false, 0, false)]
        [TestCase(false, true, 100, false)]
        public void OnlyAnEnemyTheFighterFacesIsCopied(bool alive, bool sameRegion, double fighterToFoe, bool expected) =>
            Assert.That(AutonomousGroupCombat.FoeWorthHelping(alive, sameRegion, fighterToFoe), Is.EqualTo(expected));

        [TestCase(true, true, 500, false)]
        [TestCase(true, true, DOL.AI.Brain.BotBrain.MAX_AGGRO_LIST_DISTANCE, false)]
        [TestCase(true, true, 349_651, true)]
        [TestCase(true, false, 0, true)]
        [TestCase(false, true, 100, true)]
        public void AFarDeadOrOtherRegionEnemyIsDropped(bool alive, bool sameRegion, double distance, bool expected) =>
            Assert.That(AutonomousGroupCombat.IsStaleEnemyTarget(alive, sameRegion, distance), Is.EqualTo(expected));
    }
}
