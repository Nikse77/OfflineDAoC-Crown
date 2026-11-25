using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_AutonomousRelicCarrier
    {
        [TestCase(true, true, true, true, TestName = "a live current carrier leads")]
        [TestCase(false, true, true, false, TestName = "a dead carrier does not lead")]
        [TestCase(true, false, true, false, TestName = "a bot without the relic does not lead")]
        [TestCase(true, true, false, false, TestName = "a stale carry flag does not lead")]
        public void OnlyALiveCurrentCarrierLeads(bool alive, bool carriesRelic, bool currentCarrier, bool expected) =>
            Assert.That(AutonomousBotGroupCoordinator.IsLiveRelicCarrier(alive, carriesRelic, currentCarrier),
                Is.EqualTo(expected));
    }
}
