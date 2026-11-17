using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_RvrStagingFrontierCrossing
    {
        // Owner 2026-11-17: between two frontiers only the teleporter joins them; a bot in another frontier takes the passage
        // from its own realm's border keep there instead of searching a road.
        [TestCase((ushort)100, (ushort)1)] [TestCase((ushort)200, (ushort)1)] [TestCase((ushort)1, (ushort)100)]
        [TestCase((ushort)1, (ushort)200)] [TestCase((ushort)100, (ushort)200)] [TestCase((ushort)200, (ushort)100)]
        public void LeavingOneFrontierForAnotherUsesThePassage(ushort from, ushort to) =>
            Assert.That(AutonomousRvrStaging.CrossesFrontiers(from, to), Is.True);

        [TestCase((ushort)1, (ushort)1)] [TestCase((ushort)100, (ushort)100)] [TestCase((ushort)10, (ushort)1)]
        [TestCase((ushort)1, (ushort)51)] [TestCase((ushort)249, (ushort)200)] [TestCase((ushort)0, (ushort)0)]
        public void ACapitalADungeonOrTheSameFrontierKeepsTheOrdinaryRoute(ushort from, ushort to) =>
            Assert.That(AutonomousRvrStaging.CrossesFrontiers(from, to), Is.False);
    }
}
