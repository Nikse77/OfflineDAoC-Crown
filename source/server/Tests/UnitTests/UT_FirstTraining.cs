using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_FirstTraining
{
    // level, hasAssignment, inGroup, trainingPending, pointsToSpend
    [TestCase(50, false, false, true, true, true, TestName = "a new level-50 bot goes to its trainer first")]
    [TestCase(50, true, false, true, true, false, TestName = "a bot that already has an objective is left alone")]
    [TestCase(50, false, true, true, true, false, TestName = "a bot in a party is left alone")]
    [TestCase(50, false, false, false, true, false, TestName = "a bot with nothing pending is left alone")]
    [TestCase(50, false, false, true, false, false, TestName = "a bot with no points to spend is left alone")]
    [TestCase(49, false, false, true, true, false, TestName = "below level 50 the ordinary task boundary applies")]
    [TestCase(55, false, false, true, true, true, TestName = "a level above 50 counts too")]
    public void OnlyANewLevelFiftyBotWithPointsGoesToTheTrainerFirst(int level, bool assigned, bool grouped, bool pending, bool points, bool expected) =>
        Assert.That(AutonomousObjectiveAssignments.NeedsFirstTraining(level, assigned, grouped, pending, points), Is.EqualTo(expected));
}
