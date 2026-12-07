using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-01: a level-50 RvR bot belongs in the frontier. Owner 2026-12-07: no RvR group ever enters a frontier
    /// dungeon, relic operations included; everyone is sent home. Counting needs a loaded world, so only the rule is
    /// pinned here.
    /// </summary>
    [TestFixture]
    public class UT_RvrDungeonGuard
    {
        [Test]
        public void AnRvRBotInsideADungeonIsSentHome()
        {
            Assert.That(AutonomousRvrDungeonGuard.ShouldReturnToFrontier(
                eAutonomousObjectiveKind.RvR, (ushort)276), Is.True, "Marfach Caverns");
            Assert.That(AutonomousRvrDungeonGuard.ShouldReturnToFrontier(
                eAutonomousObjectiveKind.RvR, (ushort)277), Is.True, "Hall of the Corrupt");
        }

        [Test]
        public void AnRvRPartyTakesNoDungeonCamp()
        {
            Assert.That(AutonomousRvrDungeonGuard.ShouldStayOutOfDungeons(
                eAutonomousObjectiveKind.RvR), Is.True, "a frontier party fights outdoors");
            Assert.That(AutonomousRvrDungeonGuard.ShouldStayOutOfDungeons(
                eAutonomousObjectiveKind.GroupPve), Is.False, "a PvE party still gets its dungeon");
        }

        [Test]
        public void NoRvRGroupIsEverAllowedInsideAFrontierDungeon()
        {
            Assert.That(AutonomousRvrDungeonGuard.ShouldReturnToFrontier(
                eAutonomousObjectiveKind.RvR, (ushort)246), Is.True, "Dodens Gruva, relic raid or not");
        }

        [Test]
        public void ACapitalIsNotAFrontierDungeon()
        {
            Assert.That(AutonomousRvrDungeonGuard.IsFrontierDungeon((ushort)10), Is.False, "Camelot");
            Assert.That(AutonomousRvrDungeonGuard.IsFrontierDungeon((ushort)101), Is.False, "Jordheim");
            Assert.That(AutonomousRvrDungeonGuard.IsFrontierDungeon((ushort)201), Is.False, "Tir na Nog");
            Assert.That(AutonomousRvrDungeonGuard.ShouldReturnToFrontier(
                eAutonomousObjectiveKind.RvR, (ushort)201), Is.False, "a level-50 bot trains in its capital");
            Assert.That(AutonomousRvrDungeonGuard.IsFrontierDungeon((ushort)246), Is.True, "Dodens Gruva");
        }

        [Test]
        public void ADungeonGroupKeepsItsObjective()
        {
            Assert.That(AutonomousRvrDungeonGuard.ShouldReturnToFrontier(
                eAutonomousObjectiveKind.GroupPve, (ushort)276), Is.False, "a PvE group is in the dungeon on purpose");
            Assert.That(AutonomousRvrDungeonGuard.ShouldReturnToFrontier(
                eAutonomousObjectiveKind.SoloPve, (ushort)249), Is.False, "Darkness Falls expedition");
        }

        [Test]
        public void TheFrontierIsWhereItBelongs()
        {
            Assert.That(AutonomousRvrDungeonGuard.IsPatrolRegion(1), Is.True, "Hadrian's Wall");
            Assert.That(AutonomousRvrDungeonGuard.IsPatrolRegion(100), Is.True, "Odin's Gate");
            Assert.That(AutonomousRvrDungeonGuard.IsPatrolRegion(200), Is.True, "Emain Macha");
            Assert.That(AutonomousRvrDungeonGuard.ShouldReturnToFrontier(
                eAutonomousObjectiveKind.RvR, (ushort)1), Is.False);
        }
    }
}
