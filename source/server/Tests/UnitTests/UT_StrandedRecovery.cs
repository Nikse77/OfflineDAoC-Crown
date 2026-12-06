using System.Numerics;
using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Owner 2026-12-06: Maela, leader of hibernia-06f74b-293, retried rvr-roam-103 from one spot west of Dun nGed for good
/// ("No connected exterior route", two queries each time). A bot stranded like that is released as a casualty: the third
/// failed plan in a row from the same spot releases it, and a stranded leader hands the role on exactly as a fallen one.
/// </summary>
[TestFixture]
public class UT_StrandedRecovery
{
    // GameObject's static constructor reads the quest cache; give it the empty test database.
    private EpicTestServerScope _server;

    [SetUp]
    public void SetUp() => _server = new EpicTestServerScope();

    [TearDown]
    public void TearDown() => _server?.Dispose();

    private static readonly Vector3 Spot = new(388693, 399212, 3386);

    [Test]
    public void TheThirdFailedPlanFromTheSameSpotReleases()
    {
        int failures = AutonomousStrandedRecovery.CountFailure(null, Spot, 0);
        Assert.That(failures, Is.EqualTo(1), "the first failure");
        Assert.That(AutonomousStrandedRecovery.MustRelease(failures), Is.False);

        failures = AutonomousStrandedRecovery.CountFailure(Spot, Spot + new Vector3(300, 0, 5), failures);
        Assert.That(failures, Is.EqualTo(2), "a floor step of 300 units is still the same spot");
        Assert.That(AutonomousStrandedRecovery.MustRelease(failures), Is.False);

        failures = AutonomousStrandedRecovery.CountFailure(Spot, Spot, failures);
        Assert.That(failures, Is.EqualTo(3));
        Assert.That(AutonomousStrandedRecovery.MustRelease(failures), Is.True, "stranded: released");
    }

    [Test]
    public void ABotThatMovedBetweenTwoFailuresStartsCountingAgain()
    {
        int failures = AutonomousStrandedRecovery.CountFailure(Spot, Spot + new Vector3(AutonomousStrandedRecovery.SameSpotRadius + 1, 0, 0), 2);
        Assert.That(failures, Is.EqualTo(1));
        Assert.That(AutonomousStrandedRecovery.MustRelease(failures), Is.False, "it moved: no release");
    }

    [Test]
    public void TheSeriesStaysAnchoredWhereItBegan()
    {
        Vector3? anchor = AutonomousStrandedRecovery.Anchor(null, Spot, 1);
        Assert.That(anchor, Is.EqualTo(Spot), "the first failure anchors the series");
        Vector3 stepped = Spot + new Vector3(700, 0, 0);
        int failures = AutonomousStrandedRecovery.CountFailure(anchor, stepped, 1);
        anchor = AutonomousStrandedRecovery.Anchor(anchor, stepped, failures);
        Assert.That(anchor, Is.EqualTo(Spot), "a floor step does not move the anchor");
        Vector3 steppedBack = Spot + new Vector3(-700, 0, 0);
        failures = AutonomousStrandedRecovery.CountFailure(anchor, steppedBack, failures);
        Assert.That(failures, Is.EqualTo(3), "1400 units from the previous failure, 700 from the anchor: the same spot");
        Assert.That(AutonomousStrandedRecovery.MustRelease(failures), Is.True);
    }

    [Test]
    public void ASearchStoppedByItsWorkLimitIsNotCounted()
    {
        int failures = AutonomousStrandedRecovery.CountFailure(Spot, Spot, 2, plannerLimit: true);
        Assert.That(failures, Is.EqualTo(2), "the route may still exist");
        Assert.That(AutonomousStrandedRecovery.MustRelease(failures), Is.False);
        Assert.That(AutonomousStrandedRecovery.Anchor(Spot, Spot + new Vector3(5000, 0, 0), failures, plannerLimit: true), Is.EqualTo(Spot),
            "an uncounted failure leaves the anchor where it was");
        Assert.That(AutonomousStrandedRecovery.CountFailure(null, Spot, 0, plannerLimit: true), Is.EqualTo(0));
    }

    [Test]
    public void TheFloorSearchWidensFrom300To768()
    {
        Assert.That(AutonomousStrandedRecovery.NearFloorRadius, Is.EqualTo(300));
        Assert.That(AutonomousStrandedRecovery.WideFloorRadius, Is.EqualTo(768), "the radius the stuck watchdog calls the void");
        Assert.That(AutonomousStrandedRecovery.SameSpotRadius, Is.GreaterThan(AutonomousStrandedRecovery.WideFloorRadius),
            "a floor step never starts the count again");
        Assert.That(AutonomousStuckWatchdog.IsOffMesh($"no walkable mesh exists within {AutonomousStrandedRecovery.WideFloorRadius} units"), Is.True);
    }

    [Test]
    public void AStrandedLeaderWithALivingComradeInTheRegionHandsTheRoleOn()
    {
        // The same picker as a death: the stranded spot is the death point, region 200 is where it stands.
        Assert.That(AutonomousBotGroupCoordinator.MaySucceedInZone(200, 200, alive: true, waitingAtKeep: false), Is.True);
    }

    [Test]
    public void AStrandedLeaderWhoseComradesAllWaitAtTheKeepKeepsTheRole()
    {
        // Maela on 2026-12-06: her six comrades had released to Druim Ligen and waited there.
        Assert.That(AutonomousBotGroupCoordinator.MaySucceedInZone(200, 200, alive: true, waitingAtKeep: true), Is.False);
        Assert.That(AutonomousBotGroupCoordinator.MaySucceedInZone(200, 200, alive: false, waitingAtKeep: false), Is.False, "a corpse");
        Assert.That(AutonomousBotGroupCoordinator.MaySucceedInZone(200, 100, alive: true, waitingAtKeep: false), Is.False,
            "another frontier");
    }

    private static GameBot Bot() => (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));

    [Test]
    public void AStrandedBotWithoutAPartySessionChangesNoLeader()
    {
        GameBot member = Bot();
        Assert.That(AutonomousBotGroupCoordinator.IsRvrSessionLeader(member), Is.False);
        Assert.That(AutonomousBotGroupCoordinator.SucceedStrandedLeader(member), Is.Null);
        Assert.That(AutonomousBotGroupCoordinator.SucceedStrandedLeader(null), Is.Null);
    }
}
