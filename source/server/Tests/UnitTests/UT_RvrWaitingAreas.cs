using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_RvrWaitingAreas
    {
        private static Vector2[] Svasud()
        {
            Assert.That(AutonomousRvrWaitingAreas.TryGet("Svasud Faste", out Vector2[] corners, out float z), Is.True);
            Assert.That(z, Is.EqualTo(5736f));
            return corners;
        }

        [Test]
        public void OnlySvasudFasteHasAnAreaSoFar()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousRvrWaitingAreas.TryGet("Svasud Faste", out _, out _), Is.True);
                Assert.That(AutonomousRvrWaitingAreas.TryGet("Vindsaul Faste", out _, out _), Is.False);
                Assert.That(AutonomousRvrWaitingAreas.TryGet("Castle Sauvage", out _, out _), Is.False);
                Assert.That(AutonomousRvrWaitingAreas.TryGet("Druim Ligen", out _, out _), Is.False);
            });
        }

        [Test]
        public void TheCornersAreTheOwnersFourPointsInTheGlobalCoordinatesOfUppland()
        {
            Vector2[] corners = Svasud();
            Assert.That(corners, Is.EqualTo(new[]
            {
                new Vector2(765788, 668851), new Vector2(765294, 669762), new Vector2(766860, 670243), new Vector2(767167, 669454),
            }));
        }

        [Test]
        public void InsideTellsTheAreaFromWhatIsOutsideIt()
        {
            Vector2[] corners = Svasud();
            Vector2 centre = AutonomousRvrWaitingAreas.PointAt(corners, 0.5, 0.5);
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousRvrWaitingAreas.Inside(corners, centre), Is.True);
                Assert.That(AutonomousRvrWaitingAreas.Inside(corners, new Vector2(766235, 669173)), Is.True, "the centre of the keep is inside it");
                Assert.That(AutonomousRvrWaitingAreas.Inside(corners, centre + new Vector2(5000, 0)), Is.False);
                Assert.That(AutonomousRvrWaitingAreas.Inside(corners, centre + new Vector2(0, -5000)), Is.False);
                Assert.That(AutonomousRvrWaitingAreas.PointAt(corners, 0, 0), Is.EqualTo(corners[0]));
                Assert.That(AutonomousRvrWaitingAreas.PointAt(corners, 1, 0), Is.EqualTo(corners[1]));
                Assert.That(AutonomousRvrWaitingAreas.PointAt(corners, 1, 1), Is.EqualTo(corners[2]));
                Assert.That(AutonomousRvrWaitingAreas.PointAt(corners, 0, 1), Is.EqualTo(corners[3]));
            });
        }

        [Test]
        public void EveryBotHasAPlaceOfItsOwnInsideTheAreaAndTheSameOneEveryTime()
        {
            Vector2[] corners = Svasud();
            Assert.Multiple(() =>
            {
                Vector2[] first = Enumerable.Range(2700, 300).Select(id => AutonomousRvrWaitingAreas.Candidates(corners, id).First()).ToArray();
                Assert.That(first.All(point => AutonomousRvrWaitingAreas.Inside(corners, point)), Is.True, "all inside");
                Assert.That(first.Select(point => ((int)point.X / 40, (int)point.Y / 40)).Distinct().Count(), Is.GreaterThan(220), "spread, not piled up");
                Assert.That(AutonomousRvrWaitingAreas.Candidates(corners, 2711), Is.EqualTo(AutonomousRvrWaitingAreas.Candidates(corners, 2711)));
                Assert.That(AutonomousRvrWaitingAreas.Candidates(corners, 2711).Count(), Is.EqualTo(8));
                Assert.That(Enumerable.Range(2700, 300).SelectMany(id => AutonomousRvrWaitingAreas.Candidates(corners, id))
                    .All(point => AutonomousRvrWaitingAreas.Inside(corners, point)), Is.True, "every candidate of every attempt is inside");
            });
        }
    }
}
