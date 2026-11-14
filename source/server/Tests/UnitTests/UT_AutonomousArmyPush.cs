using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Run 12 (2026-10-15): the relic army fought on one ridge for 40+ minutes; a column stuck in a fight now pushes on.</summary>
    [TestFixture]
    public class UT_AutonomousArmyPush
    {
        [Test]
        public void ColumnStuckInAFightPushesOnThenStops()
        {
            var state = new AutonomousArmyPush.State();
            Vector2 ridge = new(426464, 352192);
            long t = 1_000;
            Assert.That(AutonomousArmyPush.Update(ref state, ridge, t, true, out _), Is.False);
            Assert.That(AutonomousArmyPush.Update(ref state, ridge + new Vector2(500, 0), t + AutonomousArmyPush.StallMilliseconds - 1, true, out _), Is.False);
            Assert.That(AutonomousArmyPush.Update(ref state, ridge, t + AutonomousArmyPush.StallMilliseconds, true, out bool started), Is.True);
            Assert.That(started, Is.True);
            long pushEnd = t + AutonomousArmyPush.StallMilliseconds + AutonomousArmyPush.PushMilliseconds;
            Assert.That(AutonomousArmyPush.Update(ref state, ridge, pushEnd - 1, true, out started), Is.True);
            Assert.That(started, Is.False);
            Assert.That(AutonomousArmyPush.Update(ref state, ridge, pushEnd, true, out _), Is.False);
        }

        [Test]
        public void ColumnThatStandsWithoutFightingNeverPushes()
        {
            var state = new AutonomousArmyPush.State();
            Vector2 spot = new(361131, 400401);
            long t = 1_000;
            for (int i = 0; i <= 20; i++)
                Assert.That(AutonomousArmyPush.Update(ref state, spot, t + i * 60_000, false, out bool started) || started, Is.False,
                    "a leader waiting for its group is not a stuck fight");
        }

        [Test]
        public void ALongPauseInTheFightingRestartsTheClock()
        {
            var state = new AutonomousArmyPush.State();
            Vector2 spot = new(361131, 400401);
            long t = 1_000;
            AutonomousArmyPush.Update(ref state, spot, t, true, out _);
            long quiet = t + 2 * 60_000;
            AutonomousArmyPush.Update(ref state, spot, quiet, false, out _);
            Assert.That(AutonomousArmyPush.Update(ref state, spot, t + AutonomousArmyPush.StallMilliseconds, true, out _), Is.False,
                "the fight began again after a long quiet: four minutes are counted anew");
            Assert.That(AutonomousArmyPush.Update(ref state, spot, t + AutonomousArmyPush.StallMilliseconds + 20_000, true, out _), Is.False);
        }

        [Test]
        public void ShortPausesInAFightDoNotRestartTheClock()
        {
            var state = new AutonomousArmyPush.State();
            Vector2 spot = new(361131, 400401);
            long t = 1_000;
            bool pushing = false;
            for (long at = t; at <= t + AutonomousArmyPush.StallMilliseconds; at += 20_000)
                pushing = AutonomousArmyPush.Update(ref state, spot, at, (at / 20_000) % 2 == 0, out _);
            Assert.That(pushing, Is.True);
        }

        [Test]
        public void MarchingColumnNeverPushes()
        {
            var state = new AutonomousArmyPush.State();
            long t = 1_000;
            for (int i = 0; i < 20; i++)
                Assert.That(AutonomousArmyPush.Update(ref state, new Vector2(400_000 + i * 2_500, 350_000), t + i * 60_000, true, out _), Is.False);
        }
    }
}
