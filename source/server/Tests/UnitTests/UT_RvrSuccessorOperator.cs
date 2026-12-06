using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Owner 2026-12-06: on Dun nGed (rvr-keep-103) the door stood at 16% when the leader of midgard-06f74b-321 fell; the succession
/// gave the role to the two siege operators in turn, both left their engines and the siege was declared defended. The successor
/// is not an operator while a comrade who works no engine qualifies.
/// </summary>
[TestFixture]
public class UT_RvrSuccessorOperator
{
    private sealed record Member(string Name, bool Operator, float DistanceSquared, long Key);

    private static Member Pick(params Member[] candidates) =>
        AutonomousBotGroupCoordinator.PickRvrSuccessor(candidates, m => m.Operator, m => m.DistanceSquared, m => m.Key);

    [Test]
    public void ANearerOperatorIsPassedOverForAComradeWithoutAnEngine()
    {
        Member chosen = Pick(new("Finnununsten", true, 100, 1), new("Freidis", true, 200, 2), new("Bryborg", false, 90_000, 3));
        Assert.That(chosen.Name, Is.EqualTo("Bryborg"));
    }

    [Test]
    public void AnOperatorLeadsWhenNobodyElseQualifies()
    {
        Member chosen = Pick(new("Freidis", true, 200, 2), new("Finnununsten", true, 100, 1));
        Assert.That(chosen.Name, Is.EqualTo("Finnununsten"), "the nearest operator, so the party is never without a leader");
    }

    [Test]
    public void AmongEqualsTheNearestToTheDeathThenTheKey()
    {
        Assert.That(Pick(new("Far", false, 500, 1), new("Near", false, 100, 2)).Name, Is.EqualTo("Near"));
        Assert.That(Pick(new("Second", false, 100, 2), new("First", false, 100, 1)).Name, Is.EqualTo("First"));
    }

    [Test]
    public void NoCandidateGivesNoSuccessor()
    {
        Assert.That(Pick(), Is.Null, "the leader keeps the role through its own release");
    }
}
