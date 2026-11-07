using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_AutonomousReachablePost
{
    [Test]
    public void APostTheMeshReachesIsKeptAndOneItDoesNotIsReplacedByTheEndOfThePath()
    {
        var wanted = new Vector3(584567, 478239, 2605);
        Assert.That(AutonomousReachablePost.Decide(wanted, null), Is.EqualTo(wanted), "no answer from the mesh");
        Assert.That(AutonomousReachablePost.Decide(wanted, new Vector3(584567, 478239, 2605)), Is.EqualTo(wanted));
        Assert.That(AutonomousReachablePost.Decide(wanted, new Vector3(584567 - 120, 478239, 2601)), Is.EqualTo(wanted), "exactly the tolerance still reaches");
        var end = new Vector3(584335, 478318, 2617); // Castle Sauvage slot 14: the road ends 246 units short
        Assert.That(AutonomousReachablePost.Decide(wanted, end), Is.EqualTo(end));
    }

    [Test]
    public void AnEndOfPathOnAnotherLevelDoesNotReachThePost()
    {
        // 2026-11-06: Castle Sauvage 583984,478068,2656 (path ends on a ledge 128 above) and Hadrian's Wall 656121,292140,4851 (139 above).
        var albion = new Vector3(583984, 478068, 2656);
        var ledge = new Vector3(583984, 478179, 2784);
        Assert.That(AutonomousReachablePost.Decide(albion, ledge), Is.EqualTo(ledge));
        var midgard = new Vector3(656121, 292140, 4851);
        var midgardLedge = new Vector3(656047, 292227, 4990);
        Assert.That(AutonomousReachablePost.Decide(midgard, midgardLedge), Is.EqualTo(midgardLedge));
        Assert.That(AutonomousReachablePost.Decide(albion, new Vector3(583984, 478100, 2656 + 48)), Is.EqualTo(albion), "within the height tolerance still reaches");
    }

    // Owner 2026-11-07: the Caer Erasleigh posts were reached from the keep's centre but not from the Forest Sauvage border.
    private static readonly Vector3 Wanted = new(620918, 370752, 6138);
    private static readonly Vector3 Elsewhere = new(621100, 370600, 6138);
    private static readonly Vector3[] Borders = [new(614000, 417744, 4440), new(590000, 417744, 4000), new(640000, 380000, 5000)];

    [Test]
    public void APostEveryBorderReachesIsKeptWithoutTryingTheOthers()
    {
        int asked = 0;
        Vector3 chosen = AutonomousReachablePost.Choose([Wanted, Elsewhere], Borders, (_, _) => { asked++; return true; }, out int reached);
        Assert.That(chosen, Is.EqualTo(Wanted));
        Assert.That(reached, Is.EqualTo(Borders.Length));
        Assert.That(asked, Is.EqualTo(Borders.Length), "the other candidates are not tried");
    }

    [Test]
    public void APostTheBorderWalksIntoTheWallForIsSweptForOneEveryBorderReaches()
    {
        Vector3 chosen = AutonomousReachablePost.Choose([Wanted, Elsewhere], Borders, (_, post) => post == Elsewhere, out int reached);
        Assert.That(chosen, Is.EqualTo(Elsewhere));
        Assert.That(reached, Is.EqualTo(Borders.Length));
    }

    [Test]
    public void WhenNoPostIsReachedFromEveryBorderTheOneReachedFromTheMostWins()
    {
        // Wanted is reached from one border, Elsewhere from two: Elsewhere wins; a tie keeps the first (the wanted post).
        Vector3 chosen = AutonomousReachablePost.Choose([Wanted, Elsewhere], Borders,
            (border, post) => post == Elsewhere ? border != Borders[0] : border == Borders[0], out int reached);
        Assert.That(chosen, Is.EqualTo(Elsewhere));
        Assert.That(reached, Is.EqualTo(2));
        Vector3 tie = AutonomousReachablePost.Choose([Wanted, Elsewhere], Borders.Take(2).ToArray(),
            (border, post) => post == Wanted ? border == Borders[0] : border == Borders[1], out reached);
        Assert.That(tie, Is.EqualTo(Wanted));
        Assert.That(reached, Is.EqualTo(1));
    }

    [Test]
    public void WithNoBorderDataOrNoBorderReachingAnythingTheWantedPostStays()
    {
        Assert.That(AutonomousReachablePost.Choose([Wanted, Elsewhere], new List<Vector3>(), (_, _) => false, out int reached), Is.EqualTo(Wanted));
        Assert.That(reached, Is.EqualTo(0));
        Assert.That(AutonomousReachablePost.Choose([Wanted, Elsewhere], Borders, (_, _) => false, out reached), Is.EqualTo(Wanted));
        Assert.That(reached, Is.EqualTo(0));
    }
}
