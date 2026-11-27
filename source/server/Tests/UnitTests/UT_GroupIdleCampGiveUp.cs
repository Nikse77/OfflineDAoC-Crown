using NUnit.Framework;

namespace DOL.GS.Tests;

[TestFixture]
public sealed class UT_GroupIdleCampGiveUp
{
    [TestCase("Grinding", 599L, ExpectedResult = false, TestName = "Ten minutes not yet")]
    [TestCase("Grinding", 600L, ExpectedResult = true, TestName = "Ten minutes without shared progress: another camp")]
    [TestCase("Grinding", 3_502L, ExpectedResult = true, TestName = "Albion 052 stood 58 minutes")]
    [TestCase("Traveling", 3_000L, ExpectedResult = false, TestName = "Only the grinding phase")]
    [TestCase("Regrouping", 3_000L, ExpectedResult = false, TestName = "A regroup has its own deadlines")]
    [TestCase("Waiting for resurrection", 3_000L, ExpectedResult = false, TestName = "A resurrection wait has its own")]
    [TestCase("Grinding", -1L, ExpectedResult = false, TestName = "Not tracked (-1)")]
    public bool APartyWithoutSharedProgressGivesItsCampUp(string phase, long idleSeconds) =>
        AutonomousBotGroupCoordinator.ShouldGiveUpIdleCamp(phase, idleSeconds);

    [TestCase(eAutonomousObjectiveKind.GroupPve, "Grinding", 600L, ExpectedResult = true, TestName = "PvE at ten minutes")]
    [TestCase(eAutonomousObjectiveKind.GroupPve, "Grinding", 599L, ExpectedResult = false)]
    [TestCase(eAutonomousObjectiveKind.RvR, "Grinding", 3_000L, ExpectedResult = false, TestName = "RvR keeps its own pull-hold rule")]
    [TestCase(eAutonomousObjectiveKind.Battleground, "Grinding", 3_000L, ExpectedResult = false)]
    [TestCase(eAutonomousObjectiveKind.GroupPve, "Traveling", 3_000L, ExpectedResult = false)]
    public bool TheEarlyCampGiveUpIsPveOnly(eAutonomousObjectiveKind kind, string phase, long idleSeconds) =>
        AutonomousBotGroupCoordinator.ShouldGiveUpIdlePveCamp(kind, phase, idleSeconds);
}
