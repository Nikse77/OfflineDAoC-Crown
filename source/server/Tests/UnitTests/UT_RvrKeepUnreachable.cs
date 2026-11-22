using DOL.GS;
using DOL.GS.Tests;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-01: a force whose bot finds no route to a keep gives that keep up for a while.</summary>
    [TestFixture, NonParallelizable]
    public class UT_RvrKeepUnreachable
    {
        [SetUp] public void ResetEvents() => RvrEventTestState.Clear();
        [TearDown] public void ClearEvents() => RvrEventTestState.Clear();

        [Test]
        public void AForceAvoidsAnUnreachableKeepForTwentyMinutesAndOnlyThatForce()
        {
            long now = 5_000_000;
            Assert.That(AutonomousRvrEventLayer.IsAvoided("unreach-a", "rvr-keep-990", now), Is.False);
            AutonomousRvrEventLayer.ReportUnreachable("unreach-a", "rvr-keep-990", now);
            Assert.That(AutonomousRvrEventLayer.IsAvoided("unreach-a", "rvr-keep-990", now + 1), Is.True);
            Assert.That(AutonomousRvrEventLayer.IsAvoided("unreach-a", "rvr-keep-991", now + 1), Is.False);
            Assert.That(AutonomousRvrEventLayer.IsAvoided("unreach-b", "rvr-keep-990", now + 1), Is.False);
            Assert.That(AutonomousRvrEventLayer.IsAvoided("unreach-a", "rvr-keep-990",
                now + AutonomousRvrEventLayer.UnreachableAvoidMilliseconds + 1), Is.False);
        }

        // Owner 2026-11-22: removing a force from an unreachable siege must release it, or the group keeps the
        // "Siege in progress" phase with an open regroup and never leaves for its border keep.
        [Test]
        public void AForceRemovedForAnUnreachableKeepIsReleasedToItsGroup()
        {
            long now = 5_000_000;
            const string id = "rvr-keep-990";
            var target = new AutonomousRvrEventLayer.LiveObjective(id, "Unreachable keep",
                AutonomousRvrEventLayer.Intent.AssaultKeep, eRealm.Hibernia, 200, 300000, 400000, 100,
                false, 0, 0, 10, 2);
            var force = new AutonomousRvrEventLayer.Force("unreach-a", eRealm.Albion, 8, 50, 2);

            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(force, [target], now, 0)?.TargetId, Is.EqualTo(id));
            Assert.That(AutonomousRvrEventLayer.IsForceCommitted(force.GroupId, now + 1), Is.True);

            AutonomousRvrEventLayer.ReportUnreachable(force.GroupId, id, now + 1);

            Assert.That(AutonomousRvrEventLayer.IsAvoided(force.GroupId, id, now + 2), Is.True);
            Assert.That(AutonomousRvrEventLayer.IsForceCommitted(force.GroupId, now + 2), Is.False);
            Assert.That(AutonomousRvrEventLayer.TryConsumeRelease(force.GroupId, now + 2, out string reason), Is.True);
            Assert.That(reason, Does.Contain("unreachable"));
        }
    }
}
