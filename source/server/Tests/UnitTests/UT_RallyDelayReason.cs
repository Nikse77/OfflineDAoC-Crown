using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_RallyDelayReason
    {
        [Test]
        public void AReleasedMemberWaitingAtTheKeepIsToldApartFromOneThatMadeNoProgress()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousRvrEventLayer.RallyDelayReason([3164L, 3184L], true),
                    Is.EqualTo("Released members 3164,3184 wait at the frontier keep for their leader; retaining siege assignment"));
                Assert.That(AutonomousRvrEventLayer.RallyDelayReason([3164L], false),
                    Is.EqualTo("Assigned members 3164 made no approach progress for eight minutes; retaining siege assignment"));
            });
        }
    }
}
