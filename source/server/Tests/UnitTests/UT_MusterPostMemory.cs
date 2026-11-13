using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_MusterPostMemory
    {
        private static (ushort, int, int, eRealm, int) Key(int slot) => (1, 585085, 477504, eRealm.Albion, slot);

        [Test]
        public void ARememberedPostIsRecalledInsideTheMemoryWindow()
        {
            var key = Key(9001);
            AutonomousWorldBotController.RememberMusterPost(key, new Vector3(1, 2, 3), 1_000);
            Assert.That(AutonomousWorldBotController.TryRecallMusterPost(key, 1_000 + AutonomousWorldBotController.MusterPostMemoryMilliseconds - 1, out var known), Is.True);
            Assert.That(known.Post, Is.EqualTo(new Vector3(1, 2, 3)));
        }

        [Test]
        public void APostNotRenewedIsForgottenAfterTheMemoryWindow()
        {
            var key = Key(9002);
            AutonomousWorldBotController.RememberMusterPost(key, new Vector3(1, 2, 3), 1_000);
            Assert.That(AutonomousWorldBotController.TryRecallMusterPost(key, 1_000 + AutonomousWorldBotController.MusterPostMemoryMilliseconds, out _), Is.False);
        }

        [Test]
        public void APostRenewedEveryTurnByItsLeaderOutlivesTheFirstWindow()
        {
            var key = Key(9003);
            long window = AutonomousWorldBotController.MusterPostMemoryMilliseconds;
            for (long now = 1_000; now <= 1_000 + 2 * window; now += 1_000)
                AutonomousWorldBotController.RememberMusterPost(key, new Vector3(4, 5, 6), now);
            Assert.That(AutonomousWorldBotController.TryRecallMusterPost(key, 1_000 + 2 * window + 5_000, out var known), Is.True);
            Assert.That(known.Post, Is.EqualTo(new Vector3(4, 5, 6)));
        }

        [Test]
        public void ABotInTheMusterRegionReportsItsDistanceToThePost()
        {
            double distance = AutonomousWorldBotController.MusterDistance(true, new Vector3(0, 0, 0), new Vector3(300, 400, 0));
            Assert.That(distance, Is.EqualTo(500).Within(0.01));
        }

        [Test]
        public void ABotInAnotherRegionReportsNoDistance()
        {
            double distance = AutonomousWorldBotController.MusterDistance(false, new Vector3(0, 0, 0), new Vector3(300, 400, 0));
            Assert.That(double.IsPositiveInfinity(distance), Is.True);
        }
    }
}
