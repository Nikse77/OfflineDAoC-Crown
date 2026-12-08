using System.Collections.Concurrent;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-08: solved zone crossings are kept for good (AutonomousZoneStepStore).</summary>
    [TestFixture]
    public class UT_AutonomousZoneStepStore
    {
        [Test]
        public void NothingIsDroppedUpToCapacity() =>
            Assert.That(AutonomousZoneStepStore.ExcessToDrop(200_000, 200_000), Is.Zero);

        [Test]
        public void PastCapacityATenthGoesNotTheWholeStore() =>
            Assert.That(AutonomousZoneStepStore.ExcessToDrop(200_001, 200_000), Is.EqualTo(20_001));

        [Test]
        public void TheLeastRecentlyUsedStepsGo()
        {
            var steps = new ConcurrentDictionary<int, (AutonomousZoneBoundaryRouting.Step Step, long LastUsed)>();
            var step = new AutonomousZoneBoundaryRouting.Step(default, default);
            for (int i = 0; i < AutonomousZoneStepStore.Capacity + 1; i++) steps[i] = (step, i);
            AutonomousZoneStepStore.Trim(steps);
            Assert.That(steps.Count, Is.EqualTo(AutonomousZoneStepStore.Capacity * 9 / 10));
            Assert.That(steps.ContainsKey(0), Is.False);
            Assert.That(steps.ContainsKey(AutonomousZoneStepStore.Capacity), Is.True);
        }

        [Test]
        public void OnlyExpiredFailuresAreDropped()
        {
            var failures = new ConcurrentDictionary<int, long>();
            failures[1] = 100;
            failures[2] = 1_000;
            AutonomousZoneStepStore.DropExpired(failures, 500);
            Assert.That(failures.Keys, Is.EquivalentTo(new[] { 2 }));
        }
    }
}
