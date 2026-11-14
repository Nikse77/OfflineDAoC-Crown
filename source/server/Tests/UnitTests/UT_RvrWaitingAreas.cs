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
        public void OnlyTheThreeHomeKeepsHaveAnAreaSoFar()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousRvrWaitingAreas.TryGet("Svasud Faste", out _, out _), Is.True);
                Assert.That(AutonomousRvrWaitingAreas.TryGet("Castle Sauvage", out _, out _), Is.True);
                Assert.That(AutonomousRvrWaitingAreas.TryGet("Druim Ligen", out _, out _), Is.True);
                Assert.That(AutonomousRvrWaitingAreas.TryGet("Vindsaul Faste", out _, out _), Is.False);
                Assert.That(AutonomousRvrWaitingAreas.TryGet("Snowdonia Fortress", out _, out _), Is.False);
            });
        }

        // Owner 2026-11-14: Druim Ligen, points 47479,1689 48336,2605 47600,2948 47136,2477 of Connacht (286720,417792).
        [Test]
        public void DruimLigenHasTheOwnersFourPointsAndEveryPlaceIsInsideThem()
        {
            Assert.That(AutonomousRvrWaitingAreas.TryGet("Druim Ligen", out Vector2[] corners, out float z), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(z, Is.EqualTo(5184f));
                Assert.That(corners, Is.EqualTo(new[]
                {
                    new Vector2(334199, 419481), new Vector2(335056, 420397), new Vector2(334320, 420740), new Vector2(333856, 420269),
                }));
                Assert.That(Enumerable.Range(2700, 300).SelectMany(id => AutonomousRvrWaitingAreas.Candidates(corners, id))
                    .All(point => AutonomousRvrWaitingAreas.Inside(corners, point)), Is.True);
            });
        }

        // Owner 2026-11-14: Castle Sauvage, points 20182,59834 20220,59162 18771,59043 18748,59788 of Forest Sauvage (565248,417792).
        [Test]
        public void CastleSauvageHasTheOwnersFourPointsAndEveryPlaceIsInsideThem()
        {
            Assert.That(AutonomousRvrWaitingAreas.TryGet("Castle Sauvage", out Vector2[] corners, out float z), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(z, Is.EqualTo(2600f));
                Assert.That(corners, Is.EqualTo(new[]
                {
                    new Vector2(585430, 477626), new Vector2(585468, 476954), new Vector2(584019, 476835), new Vector2(583996, 477580),
                }));
                Assert.That(Enumerable.Range(2700, 300).SelectMany(id => AutonomousRvrWaitingAreas.Candidates(corners, id))
                    .All(point => AutonomousRvrWaitingAreas.Inside(corners, point)), Is.True);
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
        public void EveryBotFacesADirectionOfItsOwnAndTheSameOneEveryTime()
        {
            ushort[] facings = Enumerable.Range(2700, 300).Select(id => AutonomousRvrWaitingAreas.Facing(id)).ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(facings.All(heading => heading < 4096), Is.True, "a client heading");
                Assert.That(AutonomousRvrWaitingAreas.Facing(2711), Is.EqualTo(AutonomousRvrWaitingAreas.Facing(2711)));
                Assert.That(facings.Select(heading => heading / 512).Distinct().Count(), Is.EqualTo(8), "every eighth of the circle is used");
                Assert.That(facings.GroupBy(heading => heading / 512).All(group => group.Count() is > 15 and < 60), Is.True, "spread, not one way");
                Assert.That(facings.Distinct().Count(), Is.GreaterThan(200), "not a few fixed headings");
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
