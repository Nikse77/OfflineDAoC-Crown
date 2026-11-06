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
}
