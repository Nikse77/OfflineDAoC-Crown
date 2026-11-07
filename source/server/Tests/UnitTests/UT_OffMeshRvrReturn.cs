using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-11-07: two stragglers stood 18 minutes in the void after being put on the Castle Sauvage and Druim Cain rendezvous.</summary>
[TestFixture]
public class UT_OffMeshRvrReturn
{
    [Test]
    public void OnlyTheVoidReasonCountsAsOffMesh()
    {
        Assert.That(AutonomousStuckWatchdog.IsOffMesh("no walkable mesh exists within 768 units"), Is.True);
        Assert.That(AutonomousStuckWatchdog.IsOffMesh("vertical offset from walkable ground is 120 units (mesh Z 2500)"), Is.False,
            "a bridge or a shelf is not the void");
        Assert.That(AutonomousStuckWatchdog.IsOffMesh("coordinates 1,2,3 are outside every zone"), Is.False);
        Assert.That(AutonomousStuckWatchdog.IsOffMesh("region 5 is unavailable"), Is.False);
        Assert.That(AutonomousStuckWatchdog.IsOffMesh(null), Is.False);
        Assert.That(AutonomousStuckWatchdog.IsOffMesh(string.Empty), Is.False);
    }
}
