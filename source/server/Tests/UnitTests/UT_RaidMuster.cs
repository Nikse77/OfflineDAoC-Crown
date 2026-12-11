using DOL.GS;
using NUnit.Framework;
using static DOL.GS.AutonomousRvrEventLayer;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-07 (relic raid, Q1/T1): the opening muster marches with every group, extends 10/10/5 only after a new arrival, else fails. Owner 2026-12-11: at most raid_muster_missing_groups groups may be missing; the raid marches with those present.</summary>
    [TestFixture]
    public class UT_RaidMuster
    {
        private static readonly int[] Extensions = { 10, 10, 5 };

        [Test]
        public void EveryGroupThereMarches() =>
            Assert.That(DecideRaidMuster(true, 10, 10, 0, 0, 0, Extensions, out _), Is.EqualTo(RaidMusterOutcome.March));

        [Test]
        public void ANewArrivalEarnsTheNextExtension()
        {
            Assert.That(DecideRaidMuster(false, 10, 6, 0, 0, 0, Extensions, out int first), Is.EqualTo(RaidMusterOutcome.Extend));
            Assert.That(first, Is.EqualTo(10));
            Assert.That(DecideRaidMuster(false, 10, 9, 6, 0, 2, Extensions, out int third), Is.EqualTo(RaidMusterOutcome.Extend));
            Assert.That(third, Is.EqualTo(5));
        }

        [Test]
        public void NoNewArrivalFails() =>
            Assert.That(DecideRaidMuster(false, 10, 6, 6, 0, 1, Extensions, out _), Is.EqualTo(RaidMusterOutcome.Fail));

        [Test]
        public void NobodyAtTheFirstDeadlineFails() =>
            Assert.That(DecideRaidMuster(false, 10, 0, 0, 0, 0, Extensions, out _), Is.EqualTo(RaidMusterOutcome.Fail));

        [Test]
        public void NoExtensionLeftFails() =>
            Assert.That(DecideRaidMuster(false, 10, 9, 8, 0, 3, Extensions, out _), Is.EqualTo(RaidMusterOutcome.Fail));

        [Test]
        public void NoExtensionsConfiguredFails() =>
            Assert.That(DecideRaidMuster(false, 10, 5, 0, 0, 0, new int[0], out _), Is.EqualTo(RaidMusterOutcome.Fail));

        [Test]
        public void OneMissingWithinToleranceMarchesWithThosePresent() =>
            Assert.That(DecideRaidMuster(false, 10, 9, 0, 2, 0, Extensions, out _), Is.EqualTo(RaidMusterOutcome.MarchWithPresent));

        [Test]
        public void TwoMissingWithinToleranceMarchesWithThosePresent() =>
            Assert.That(DecideRaidMuster(false, 10, 8, 0, 2, 0, Extensions, out _), Is.EqualTo(RaidMusterOutcome.MarchWithPresent));

        [Test]
        public void ThreeMissingNeedsTheNextExtension()
        {
            Assert.That(DecideRaidMuster(false, 10, 7, 0, 2, 0, Extensions, out int minutes), Is.EqualTo(RaidMusterOutcome.Extend));
            Assert.That(minutes, Is.EqualTo(10));
            Assert.That(DecideRaidMuster(false, 10, 7, 7, 2, 1, Extensions, out _), Is.EqualTo(RaidMusterOutcome.Fail));
        }

        [Test]
        public void NobodyPresentNeverMarchesWithPresent() =>
            Assert.That(DecideRaidMuster(false, 10, 0, 0, 2, 0, Extensions, out _), Is.EqualTo(RaidMusterOutcome.Fail));

        [Test]
        public void ToleranceZeroKeepsTheOldRule() =>
            Assert.That(DecideRaidMuster(false, 10, 9, 0, 0, 0, Extensions, out _), Is.EqualTo(RaidMusterOutcome.Extend));

        [Test]
        public void ToleranceZeroNeverReturnsMarchWithPresent() =>
            Assert.That(DecideRaidMuster(false, 10, 10, 0, 0, 0, Extensions, out _), Is.EqualTo(RaidMusterOutcome.Extend));
    }
}
