using System;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_AutonomousBotParking
    {
        [Test]
        public void CanParkRequiresTheFullTownIdlePause()
        {
            Assert.That(AutonomousBotParking.CanPark(true, true, false, false, false, true), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousBotParking.CanPark(false, true, false, false, false, true), Is.False);
                Assert.That(AutonomousBotParking.CanPark(true, false, false, false, false, true), Is.False);
                Assert.That(AutonomousBotParking.CanPark(true, true, true, false, false, true), Is.False);
                Assert.That(AutonomousBotParking.CanPark(true, true, false, true, false, true), Is.False);
                Assert.That(AutonomousBotParking.CanPark(true, true, false, false, true, true), Is.False);
                Assert.That(AutonomousBotParking.CanPark(true, true, false, false, false, false), Is.False);
            });
        }

        [Test]
        public void IntentionalTownIdleNeedsTheFlagThePhaseAndTheDeadline()
        {
            DateTime now = DateTime.UtcNow;
            var record = new OfflineWorldBotRecord
            {
                ObjectiveAssignmentId = "between-pve-services-D-1-123",
                ObjectivePhase = AutonomousWorldBotController.TownIdlePhase,
                Activity = AutonomousWorldBotController.TownIdlePhase,
                ObjectiveExpiresUtc = now.AddMinutes(10).ToString("O"),
            };

            Assert.Multiple(() =>
            {
                Assert.That(AutonomousObjectiveAssignments.IsIntentionalTownIdle(record, now), Is.True);
                Assert.That(AutonomousObjectiveAssignments.IsIntentionalTownIdle(record, now.AddMinutes(11)), Is.False);

                record.ObjectivePhase = "Between tasks";
                Assert.That(AutonomousObjectiveAssignments.IsIntentionalTownIdle(record, now), Is.False);

                record.ObjectivePhase = AutonomousWorldBotController.TownIdlePhase;
                record.ObjectiveAssignmentId = "between-pve-services-T-1-123";
                Assert.That(AutonomousObjectiveAssignments.IsIntentionalTownIdle(record, now), Is.False);
            });
        }
    }
}
