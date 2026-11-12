using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_CompanionReleaseAtOnce
{
    // temporary, active, sameGroup, ownerAlive, ownerActive, ownerReleased, ownerFar
    [TestCase(true, true, true, true, true, true, false, true, TestName = "the owner has just released")]
    [TestCase(true, true, true, true, true, false, true, true, TestName = "the owner is far away")]
    [TestCase(true, true, true, true, true, true, true, true, TestName = "released and far")]
    [TestCase(true, true, true, true, true, false, false, false, TestName = "the owner is near and has not released: the normal wait")]
    [TestCase(true, true, true, false, true, true, true, false, TestName = "a dead owner holds the helper")]
    [TestCase(true, true, true, true, false, true, true, false, TestName = "an inactive owner holds the helper")]
    [TestCase(true, true, false, true, true, true, true, false, TestName = "a helper outside the owner's group stays")]
    [TestCase(true, false, true, true, true, true, true, false, TestName = "an inactive helper is not released")]
    [TestCase(false, true, true, true, true, true, true, false, TestName = "only /spawn helpers: never a gamebot")]
    public void ReleaseAtOnceFollowsTheOwner(bool temporary, bool active, bool sameGroup, bool ownerAlive, bool ownerActive,
        bool ownerReleased, bool ownerFar, bool expected) =>
        Assert.That(TemporaryCompanionRecovery.ReleasesAtOnce(temporary, active, sameGroup, ownerAlive, ownerActive, ownerReleased, ownerFar),
            Is.EqualTo(expected));

    [Test]
    public void TheRecallDistanceIsTheLeashAlreadyInUse() =>
        Assert.That(TemporaryCompanionRecovery.MaximumLeaderDistance, Is.EqualTo(3000));
}
