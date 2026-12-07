using DOL.GS;
using NUnit.Framework;
using static DOL.GS.AutonomousRvrEventLayer;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-07 (relic raid, Q1/T1): the opening muster marches with every group, extends 10/10/5 only after a new arrival, else fails.</summary>
    [TestFixture]
    public class UT_RaidMuster
    {
        private static readonly int[] Extensions = { 10, 10, 5 };

        [Test]
        public void EveryGroupThereMarches() =>
            Assert.That(DecideRaidMuster(true, 10, 0, 0, Extensions, out _), Is.EqualTo(RaidMusterOutcome.March));

        [Test]
        public void ANewArrivalEarnsTheNextExtension()
        {
            Assert.That(DecideRaidMuster(false, 6, 0, 0, Extensions, out int first), Is.EqualTo(RaidMusterOutcome.Extend));
            Assert.That(first, Is.EqualTo(10));
            Assert.That(DecideRaidMuster(false, 9, 6, 2, Extensions, out int third), Is.EqualTo(RaidMusterOutcome.Extend));
            Assert.That(third, Is.EqualTo(5));
        }

        [Test]
        public void NoNewArrivalFails() =>
            Assert.That(DecideRaidMuster(false, 6, 6, 1, Extensions, out _), Is.EqualTo(RaidMusterOutcome.Fail));

        [Test]
        public void NobodyAtTheFirstDeadlineFails() =>
            Assert.That(DecideRaidMuster(false, 0, 0, 0, Extensions, out _), Is.EqualTo(RaidMusterOutcome.Fail));

        [Test]
        public void NoExtensionLeftFails() =>
            Assert.That(DecideRaidMuster(false, 9, 8, 3, Extensions, out _), Is.EqualTo(RaidMusterOutcome.Fail));

        [Test]
        public void NoExtensionsConfiguredFails() =>
            Assert.That(DecideRaidMuster(false, 5, 0, 0, new int[0], out _), Is.EqualTo(RaidMusterOutcome.Fail));
    }
}
