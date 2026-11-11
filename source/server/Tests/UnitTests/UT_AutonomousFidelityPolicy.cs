using NUnit.Framework;

namespace DOL.GS.Tests;

[TestFixture]
public sealed class UT_AutonomousFidelityPolicy
{
    [Test]
    public void NearbyHumanGetsHighestFidelity()
    {
        Assert.That(AutonomousFidelityPolicy.Select(true, true, 2500), Is.EqualTo(eAutonomousFidelity.NearbyHuman));
        Assert.That(AutonomousFidelityPolicy.Select(true, false, 2500), Is.EqualTo(eAutonomousFidelity.Efficient));
    }

    [Test]
    public void RemoteCombatStillRunsFrequentlyEnoughToProgress()
    {
        int remote = AutonomousFidelityPolicy.IntervalMilliseconds(eAutonomousThinkMode.Combat, eAutonomousFidelity.Efficient);
        Assert.That(remote, Is.LessThanOrEqualTo(500));
        Assert.That(AutonomousFidelityPolicy.CandidateLimit(eAutonomousFidelity.Efficient), Is.GreaterThan(0));
    }

    [Test]
    public void RemotePlanningIsCheaperThanNearbyPlanning()
    {
        int nearby = AutonomousFidelityPolicy.IntervalMilliseconds(eAutonomousThinkMode.Planning, eAutonomousFidelity.NearbyHuman);
        int remote = AutonomousFidelityPolicy.IntervalMilliseconds(eAutonomousThinkMode.Planning, eAutonomousFidelity.Efficient);
        Assert.That(remote, Is.GreaterThan(nearby));
    }

    [Test]
    public void PopulationPressureNeverSlowsCombatReaction()
    {
        int ordinary = AutonomousFidelityPolicy.IntervalMilliseconds(
            eAutonomousThinkMode.Combat, eAutonomousFidelity.Efficient, 300);
        int targetPopulation = AutonomousFidelityPolicy.IntervalMilliseconds(
            eAutonomousThinkMode.Combat, eAutonomousFidelity.Efficient, 1_500);

        Assert.That(targetPopulation, Is.EqualTo(ordinary));
        Assert.That(targetPopulation, Is.LessThanOrEqualTo(500));
    }

    [Test]
    public void TargetPopulationPlanningRemainsBoundedAndStaggered()
    {
        int interval = AutonomousFidelityPolicy.IntervalMilliseconds(
            eAutonomousThinkMode.Planning, eAutonomousFidelity.Efficient, 1_500);
        int first = AutonomousFidelityPolicy.Stagger(interval, 101);
        int second = AutonomousFidelityPolicy.Stagger(interval, 102);

        Assert.Multiple(() =>
        {
            Assert.That(interval, Is.LessThanOrEqualTo(12_000));
            Assert.That(first, Is.GreaterThanOrEqualTo(interval));
            Assert.That(first, Is.LessThan(interval + interval / 8));
            Assert.That(second, Is.Not.EqualTo(first));
        });
    }

    // Owner 2026-11-11: a group bot that is going through its buffs thinks every second instead of every 4 to 10.
    [TestCase(eAutonomousFidelity.NearbyHuman)]
    [TestCase(eAutonomousFidelity.Standard)]
    [TestCase(eAutonomousFidelity.Efficient)]
    public void ABuffSequenceThinksEverySecondAtAnyDistanceAndPopulation(eAutonomousFidelity fidelity)
    {
        int planning = AutonomousFidelityPolicy.IntervalMilliseconds(eAutonomousThinkMode.Planning, fidelity, 2_700);
        Assert.That(planning, Is.GreaterThan(AutonomousFidelityPolicy.BuffSequenceThinkMilliseconds));
        Assert.That(AutonomousFidelityPolicy.BuffSequenceInterval(planning, true),
            Is.EqualTo(AutonomousFidelityPolicy.BuffSequenceThinkMilliseconds));
        Assert.That(AutonomousFidelityPolicy.BuffSequenceInterval(planning, false), Is.EqualTo(planning));
    }

    [Test]
    public void ABuffSequenceNeverSlowsAnAlreadyFasterThink()
    {
        Assert.That(AutonomousFidelityPolicy.BuffSequenceInterval(250, true), Is.EqualTo(250));
        Assert.That(AutonomousFidelityPolicy.BuffSequenceInterval(300, true), Is.EqualTo(300));
        Assert.That(AutonomousFidelityPolicy.BuffSequenceThinkMilliseconds, Is.EqualTo(1_000));
        Assert.That(AutonomousFidelityPolicy.BuffSequenceHoldMilliseconds, Is.GreaterThan(3_500));
    }
}
