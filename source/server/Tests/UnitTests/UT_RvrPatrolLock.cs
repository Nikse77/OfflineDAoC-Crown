using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-10: a patrol of 20 to 45 minutes first (it was thirty), and as long between one objective and the next.</summary>
    [TestFixture]
    public class UT_RvrPatrolLock
    {
        private const long Patrol = AutonomousRvrPatrolLock.MinimumMilliseconds;

        [SetUp]
        public void Reset()
        {
            AutonomousRvrPatrolLock.Clear();
            AutonomousRvrPatrolLock.Roll = () => 0d;
        }

        [TearDown]
        public void Restore() => AutonomousRvrPatrolLock.Roll = () => System.Random.Shared.NextDouble();

        [Test]
        public void ThePatrolIsBetweenTwentyAndFortyFiveMinutes()
        {
            Assert.That(AutonomousRvrPatrolLock.MinimumMilliseconds, Is.EqualTo(20 * 60_000L));
            Assert.That(AutonomousRvrPatrolLock.MaximumMilliseconds, Is.EqualTo(45 * 60_000L));
            AutonomousRvrPatrolLock.Roll = () => 0d;
            Assert.That(AutonomousRvrPatrolLock.DrawMilliseconds(), Is.EqualTo(20 * 60_000L));
            AutonomousRvrPatrolLock.Roll = () => 0.5;
            Assert.That(AutonomousRvrPatrolLock.DrawMilliseconds(), Is.EqualTo(32 * 60_000L + 30_000L));
            AutonomousRvrPatrolLock.Roll = () => 0.999999;
            Assert.That(AutonomousRvrPatrolLock.DrawMilliseconds(), Is.InRange(44 * 60_000L, 45 * 60_000L));
        }

        [Test]
        public void EachForceDrawsItsOwnPatrol()
        {
            double[] rolls = { 0d, 1d };
            int next = 0;
            AutonomousRvrPatrolLock.Roll = () => rolls[next++];
            Assert.That(AutonomousRvrPatrolLock.Holds("lock-x", 0), Is.True);
            Assert.That(AutonomousRvrPatrolLock.Holds("lock-y", 0), Is.True);
            long afterShort = AutonomousRvrPatrolLock.MinimumMilliseconds;
            Assert.That(AutonomousRvrPatrolLock.Holds("lock-x", afterShort), Is.False);
            Assert.That(AutonomousRvrPatrolLock.Holds("lock-y", afterShort), Is.True);
            Assert.That(AutonomousRvrPatrolLock.Holds("lock-y", AutonomousRvrPatrolLock.MaximumMilliseconds), Is.False);
        }

        [Test]
        public void ANewForceStartsWithThirtyMinutesOfPatrol()
        {
            Assert.That(AutonomousRvrPatrolLock.Holds("lock-a", 1_000), Is.True);
            Assert.That(AutonomousRvrPatrolLock.Holds("lock-a", 1_000 + Patrol - 1), Is.True);
            Assert.That(AutonomousRvrPatrolLock.Holds("lock-a", 1_000 + Patrol), Is.False);
            Assert.That(AutonomousRvrPatrolLock.Expired("lock-a", 1_000 + Patrol), Is.True);
        }

        [Test]
        public void AssemblyRestartsTheThirtyMinutes()
        {
            AutonomousRvrPatrolLock.Holds("lock-b", 1_000);
            AutonomousRvrPatrolLock.Begin("lock-b", 600_000);
            Assert.That(AutonomousRvrPatrolLock.Holds("lock-b", 600_000 + Patrol - 1), Is.True);
        }

        [Test]
        public void AnEventEndsTheLockAndTheNextPatrolStartsANewOne()
        {
            AutonomousRvrPatrolLock.Begin("lock-c", 0);
            AutonomousRvrPatrolLock.ChoiceMade("lock-c", Patrol, sharedEvent: true);
            Assert.That(AutonomousRvrPatrolLock.Expired("lock-c", Patrol + 1), Is.False);
            // The event is over: the force asks again and patrols for thirty minutes from now.
            long over = Patrol + 3_600_000;
            Assert.That(AutonomousRvrPatrolLock.Holds("lock-c", over), Is.True);
            Assert.That(AutonomousRvrPatrolLock.Holds("lock-c", over + Patrol - 1), Is.True);
            Assert.That(AutonomousRvrPatrolLock.Holds("lock-c", over + Patrol), Is.False);
        }

        [Test]
        public void APatrolChosenAgainLastsThirtyMinutesToo()
        {
            AutonomousRvrPatrolLock.Begin("lock-d", 0);
            AutonomousRvrPatrolLock.ChoiceMade("lock-d", Patrol, sharedEvent: false);
            Assert.That(AutonomousRvrPatrolLock.Holds("lock-d", Patrol + Patrol - 1), Is.True);
            Assert.That(AutonomousRvrPatrolLock.Holds("lock-d", Patrol + Patrol), Is.False);
        }
    }
}
