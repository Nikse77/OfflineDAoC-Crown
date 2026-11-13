using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_KeepRegroupPoint
    {
        [Test]
        public void ALeaderNearTheKeepCentreAtTheKeepHeightIsInsideAndOneFarAwayOrFarAboveIsNot()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousKeepRegroupPoint.IsInside(1_000, 0, 900, 0, 0, 0), Is.True);
                Assert.That(AutonomousKeepRegroupPoint.IsInside(3_500, 0, 0, 0, 0, 0), Is.False, "too far across");
                Assert.That(AutonomousKeepRegroupPoint.IsInside(100, 0, 2_000, 0, 0, 0), Is.False, "another level");
            });
        }

        [Test]
        public void TheRegroupPointLiesOutsideTheGateOnTheLineFromTheKeepCentre()
        {
            Vector2 point = AutonomousKeepRegroupPoint.OutsideTheGate(new(0, 0), new(1_000, 0), 700);
            Assert.That(point.X, Is.EqualTo(1_700).Within(0.01));
            Assert.That(point.Y, Is.EqualTo(0).Within(0.01));
            Vector2 diagonal = AutonomousKeepRegroupPoint.OutsideTheGate(new(100, 100), new(100, -400), 500);
            Assert.That(diagonal.X, Is.EqualTo(100).Within(0.01));
            Assert.That(diagonal.Y, Is.EqualTo(-900).Within(0.01));
            Assert.That(AutonomousKeepRegroupPoint.OutsideTheGate(new(5, 5), new(5, 5), 700), Is.EqualTo(new Vector2(5, 5)), "a gate at the centre has no outside");
        }
    }
}
