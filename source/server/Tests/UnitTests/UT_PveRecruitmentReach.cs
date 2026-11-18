using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-18: a PvE group recruits within 30,000 units, the reach grows 30,000 a minute, and after ten minutes there is no limit.</summary>
    [TestFixture]
    public class UT_PveRecruitmentReach
    {
        [Test] public void TheReachStartsAtThirtyThousandAndGrowsThirtyThousandAMinute()
        {
            Assert.That(AutonomousBotGroupCoordinator.PveRecruitmentDistance(0), Is.EqualTo(30_000));
            Assert.That(AutonomousBotGroupCoordinator.PveRecruitmentDistance(60_000), Is.EqualTo(60_000));
            Assert.That(AutonomousBotGroupCoordinator.PveRecruitmentDistance(5 * 60_000), Is.EqualTo(180_000));
            Assert.That(AutonomousBotGroupCoordinator.PveRecruitmentDistance(9 * 60_000), Is.EqualTo(300_000));
            Assert.That(AutonomousBotGroupCoordinator.PveRecruitmentDistance(9 * 60_000 + 59_000), Is.GreaterThan(
                AutonomousBotGroupCoordinator.PveRecruitmentDistance(9 * 60_000)));
        }

        [Test] public void AfterTenMinutesThereIsNoLimitAndTheReachNeverShrinks()
        {
            Assert.That(AutonomousBotGroupCoordinator.PveRecruitmentDistance(
                AutonomousBotGroupCoordinator.PveRecruitmentUnlimitedAfterMilliseconds), Is.EqualTo(int.MaxValue));
            Assert.That(AutonomousBotGroupCoordinator.PveRecruitmentDistance(long.MaxValue), Is.EqualTo(int.MaxValue));
            Assert.That(AutonomousBotGroupCoordinator.PveRecruitmentDistance(-5_000), Is.EqualTo(30_000));
        }

        [Test] public void AMemberFartherThanTheReachIsNotRecruitedAndOneInsideIs()
        {
            Assert.That(AutonomousBotGroupCoordinator.CanRecruitPveMember(false, false, false, false, false, 200_000), Is.False);
            Assert.That(AutonomousBotGroupCoordinator.CanRecruitPveMember(false, false, false, false, false, 200_000,
                AutonomousBotGroupCoordinator.PveRecruitmentDistance(2 * 60_000)), Is.False);
            Assert.That(AutonomousBotGroupCoordinator.CanRecruitPveMember(false, false, false, false, false, 200_000,
                AutonomousBotGroupCoordinator.PveRecruitmentDistance(6 * 60_000)), Is.True);
            Assert.That(AutonomousBotGroupCoordinator.CanRecruitPveMember(false, false, false, false, false, 900_000,
                AutonomousBotGroupCoordinator.PveRecruitmentDistance(10 * 60_000)), Is.True);
            // The wider reach changes only the distance: a busy member is still refused.
            Assert.That(AutonomousBotGroupCoordinator.CanRecruitPveMember(false, false, true, false, false, 200_000, int.MaxValue), Is.False);
        }
    }
}
