using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-11-08: twelve fixed patrol points per zone, spread over the zone and not all close together.</summary>
[TestFixture]
public class UT_RvrPatrolPoints
{
    private static Vector3[] Grid(int side, float step) =>
        [.. Enumerable.Range(0, side).SelectMany(i => Enumerable.Range(0, side).Select(j => new Vector3(i * step, j * step, 0)))];

    [Test]
    public void TwelvePointsAreTakenFromAHundredCandidates() =>
        Assert.That(AutonomousRvrPatrolPoints.Spread(Grid(10, 6_000), 12), Has.Length.EqualTo(12));

    [Test]
    public void ThePointsCoverTheAreaInsteadOfCrowdingInOnePlace()
    {
        // candidates crowded in one corner (a hundred camps) plus a few far ones: the far ones must be chosen too
        Vector3[] crowded = [.. Grid(10, 400), new(60_000, 0, 0), new(0, 60_000, 0), new(60_000, 60_000, 0), new(30_000, 30_000, 0)];

        Vector3[] points = AutonomousRvrPatrolPoints.Spread(crowded, 12);

        Assert.That(points, Has.Length.EqualTo(12));
        Assert.That(points.Where(p => p.X > 20_000 || p.Y > 20_000).Count(), Is.GreaterThanOrEqualTo(4), "the far candidates are all used");
        float nearest = points.SelectMany((a, i) => points.Skip(i + 1).Select(b => Vector2.Distance(new(a.X, a.Y), new(b.X, b.Y)))).Min();
        Assert.That(nearest, Is.GreaterThanOrEqualTo(AutonomousRvrPatrolPoints.MinimumSeparation));
    }

    [Test]
    public void FewerCandidatesThanPointsGiveWhatThereIsAndNothingGivesNothing()
    {
        Assert.That(AutonomousRvrPatrolPoints.Spread(Grid(2, 5_000), 12), Has.Length.EqualTo(4));
        Assert.That(AutonomousRvrPatrolPoints.Spread([], 12), Is.Empty);
    }

    [Test]
    public void TwoCandidatesCloserThanTheSeparationCountAsOne() =>
        Assert.That(AutonomousRvrPatrolPoints.Spread([new(0, 0, 0), new(100, 0, 0), new(5_000, 0, 0)], 12), Has.Length.EqualTo(2));

    [Test]
    public void ACandidateWithNoWayFromTheFirstPointIsLeftOut()
    {
        Vector3[] candidates = [.. Grid(5, 6_000)];

        Vector3[] points = AutonomousRvrPatrolPoints.Spread(candidates, 12, (from, to) => to.X <= 12_000);

        Assert.That(points, Is.Not.Empty);
        Assert.That(points.Where(p => p.X > 12_000), Is.Empty, "a shelf the first point cannot reach is not a patrol point");
    }

    [Test]
    public void IfTheFirstPointSitsOnAnIslandTheNextOneNearTheCentreIsTried()
    {
        Vector3[] candidates = [new(0, 0, 0), new(6_000, 0, 0), new(12_000, 0, 0), new(18_000, 0, 0), new(24_000, 0, 0)];
        Vector3 island = new(12_000, 0, 0);   // the nearest the centre: a lone patch of mesh

        Vector3[] points = AutonomousRvrPatrolPoints.Spread(candidates, 12, (from, to) => from == island ? false : true);

        Assert.That(points, Has.Length.EqualTo(5), "the island is dropped and the rest are all reachable from another first point");
    }

    [Test]
    public void TheTwelveFrontierZonesAreNamed() =>
        Assert.That(AutonomousRvrRoamZones.AllZones.Distinct().Count(), Is.EqualTo(12));
}
