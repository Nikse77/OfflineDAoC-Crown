using System;
using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-21: an RvR party route in a frontier zone stays 1,000 units from the big borders of the walkable ground wherever the
    /// ground allows it, by leaving the polygons within the margin out of the path (<see cref="AutonomousFrontierBorder"/>). Covered here:
    /// the file, the distance of a cell, the exempt ellipses, the cells that are flagged and the choice of where the route enters and leaves
    /// the allowed ground. The flags on a loaded mesh and the paths of Detour need a mesh.
    /// </summary>
    [TestFixture]
    public class UT_FrontierBorder
    {
        // A 2 x 2 grid of 256-unit cells at (1000, 2000): north west at the border (0) and an ellipse over it, north east 1000 units from a
        // border, south west off the mesh, south east 80 units from a border.
        private static string Json(string data = null) =>
            "{\"version\":1,\"grid\":2,\"unit\":8,\"zones\":{\"214\":{\"region\":200,\"x\":1000,\"y\":2000,\"cell\":256,\"data\":\"" +
            (data ?? Convert.ToBase64String(new byte[] { 0, 125, 255, 10 })) +
            "\",\"exempt\":[[1200,2200,100,50]]}}}";

        private static AutonomousFrontierBorder.ZoneField Field() => AutonomousFrontierBorder.Parse(Json())[214];

        [Test]
        public void TheFileGivesTheCornerTheCellsAndTheExemptEllipses()
        {
            AutonomousFrontierBorder.ZoneField field = Field();
            Assert.That(field.Region, Is.EqualTo(200));
            Assert.That(field.X, Is.EqualTo(1000));
            Assert.That(field.Cell, Is.EqualTo(256));
            Assert.That(field.Exempt, Has.Length.EqualTo(1));
        }

        [Test]
        public void ADistanceIsOneByteOfEightUnitsAndTheCellIsTheOneThePointFallsIn()
        {
            AutonomousFrontierBorder.ZoneField field = Field();
            Assert.That(AutonomousFrontierBorder.DistanceAt(field, 1100, 2100), Is.EqualTo(0f), "north west cell");
            Assert.That(AutonomousFrontierBorder.DistanceAt(field, 1300, 2100), Is.EqualTo(1000f), "north east cell: 125 x 8");
            Assert.That(AutonomousFrontierBorder.DistanceAt(field, 1100, 2300), Is.Null, "255 is off the mesh");
            Assert.That(AutonomousFrontierBorder.DistanceAt(field, 1300, 2300), Is.EqualTo(80f), "south east cell: 10 x 8");
        }

        [Test]
        public void APointOutsideTheGridHasNoDistance()
        {
            AutonomousFrontierBorder.ZoneField field = Field();
            Assert.That(AutonomousFrontierBorder.DistanceAt(field, 999, 2100), Is.Null);
            Assert.That(AutonomousFrontierBorder.DistanceAt(field, 1100, 1999), Is.Null);
            Assert.That(AutonomousFrontierBorder.DistanceAt(field, 1512, 2100), Is.Null, "the grid ends at 1000 + 2 x 256");
        }

        [Test]
        public void AGridOfTheWrongSizeIsLeftOut()
        {
            Assert.That(AutonomousFrontierBorder.Parse(Json(Convert.ToBase64String(new byte[] { 1, 2, 3 }))), Is.Empty);
        }

        [TestCase(1200f, 2200f, true)]   // the centre
        [TestCase(1290f, 2200f, true)]   // inside, along the half width of 100
        [TestCase(1310f, 2200f, false)]  // just outside it
        [TestCase(1200f, 2240f, true)]   // inside, along the half height of 50
        [TestCase(1200f, 2260f, false)]
        [TestCase(1280f, 2240f, false)]  // the corner of the rectangle is outside the ellipse (0.8 squared twice is 1.28)
        public void OnlyTheInsideOfAnEllipseIsExempt(float x, float y, bool expected) =>
            Assert.That(AutonomousFrontierBorder.IsExempt(Field(), x, y), Is.EqualTo(expected));

        [TestCase(1100f, 2100f, false)]  // at the border and outside the ellipse: not allowed
        [TestCase(1200f, 2200f, true)]   // at the border but inside the ellipse: allowed
        [TestCase(1300f, 2100f, true)]   // exactly the margin
        [TestCase(1300f, 2300f, false)]  // 80 units from a border
        [TestCase(1100f, 2300f, true)]   // off the mesh: not judged
        [TestCase(5000f, 5000f, true)]   // off the grid: not judged
        public void GroundIsAllowedWhenTheMarginIsKeptOrInsideAnEllipse(float x, float y, bool expected) =>
            Assert.That(AutonomousFrontierBorder.IsAllowed(Field(), x, y), Is.EqualTo(expected));

        [Test]
        public void TheFlaggedCellsAreTheOnesOnTheMeshNearerThanTheMarginAndOutsideTheEllipses()
        {
            // North west is at the border but its centre (1128, 2128) is outside the ellipse; south east is 80 from a border; the others
            // are 1,000 away or off the mesh.
            var cells = AutonomousFrontierBorder.MarginCells(Field());
            Assert.That(cells, Has.Count.EqualTo(2));
            Assert.That(cells.Select(cell => (cell.X, cell.Y)), Is.EquivalentTo(new[] { (1128f, 2128f), (1384f, 2384f) }));
        }

        [Test]
        public void TheRouteEntersAtTheFirstAllowedNodeAndLeavesAtTheLast()
        {
            bool[] allowed = [false, true, false, true, false];
            Assert.That(AutonomousFrontierBorder.TryEnds(i => allowed[i], allowed.Length, out int first, out int last), Is.True);
            Assert.That((first, last), Is.EqualTo((1, 3)));
        }

        [Test]
        public void ARouteNeedsTwoAllowedNodes()
        {
            bool[] one = [false, true, false];
            Assert.That(AutonomousFrontierBorder.TryEnds(i => one[i], one.Length, out _, out _), Is.False);
            Assert.That(AutonomousFrontierBorder.TryEnds(_ => false, 4, out _, out _), Is.False);
        }

        [Test]
        public void TheLengthOfARouteIsThatOfItsPolyline()
        {
            WrappedPathfindingNode[] nodes =
            [
                new(new Vector3(0, 0, 0), EDtPolyFlags.Walk), new(new Vector3(3, 4, 0), EDtPolyFlags.Walk),
                new(new Vector3(3, 4, 12), EDtPolyFlags.Walk), new(new Vector3(100, 100, 100), EDtPolyFlags.Walk),
            ];
            Assert.That(AutonomousFrontierBorder.Length(nodes, 3), Is.EqualTo(17f).Within(0.001f), "only the first three count");
            Assert.That(AutonomousFrontierBorder.Length(nodes, 1), Is.EqualTo(0f));
        }

        [Test]
        public void TheMarginFiltersLeaveTheFlaggedGroundOutAndKeepTheOthers()
        {
            EDtPolyFlags[] ordinary = [EDtPolyFlags.All ^ EDtPolyFlags.Disabled, EDtPolyFlags.BlockingDoor];
            EDtPolyFlags[] margin = AutonomousFrontierBorder.MarginFilters(ordinary);
            Assert.That(margin[0], Is.EqualTo(ordinary[0]), "what may be walked on is the same");
            Assert.That(margin[1], Is.EqualTo(EDtPolyFlags.BlockingDoor | EDtPolyFlags.NearBorder));
            Assert.That(ordinary[1], Is.EqualTo(EDtPolyFlags.BlockingDoor), "the ordinary filters are not changed");
            Assert.That((ordinary[0] & EDtPolyFlags.NearBorder) != 0, Is.True, "the ordinary filters still include the flagged ground");
        }

        [Test]
        public void TheMarginAndTheLongestDetourAreTheOwnersNumbers()
        {
            Assert.That(AutonomousFrontierBorder.Margin, Is.EqualTo(1_000f));
            Assert.That(AutonomousFrontierBorder.LongestDetour, Is.EqualTo(1.6f));
        }

        [Test]
        public void ACrossingOnAllowedGroundOnBothSidesComesBeforeOneAtACorner()
        {
            Assert.That(AutonomousFrontierBorder.SeamPenaltyFor(true, true), Is.EqualTo(0f));
            Assert.That(AutonomousFrontierBorder.SeamPenaltyFor(false, true), Is.EqualTo(AutonomousFrontierBorder.OffMarginSeamPenalty));
            Assert.That(AutonomousFrontierBorder.SeamPenaltyFor(true, false), Is.EqualTo(AutonomousFrontierBorder.OffMarginSeamPenalty));
            Assert.That(AutonomousFrontierBorder.SeamPenaltyFor(false, false), Is.EqualTo(AutonomousFrontierBorder.OffMarginSeamPenalty));
            // Far larger than any squared distance on a map of 65,536 units, so that it decides the order, and still a normal float.
            Assert.That(AutonomousFrontierBorder.OffMarginSeamPenalty, Is.GreaterThan(2f * 65_536f * 65_536f * 2));
            Assert.That(float.IsFinite(AutonomousFrontierBorder.OffMarginSeamPenalty + 2 * 65_536f * 65_536f), Is.True);
        }

        [Test]
        public void AZoneTheFileDoesNotListAllowsEveryCrossing() =>
            Assert.That(AutonomousFrontierBorder.IsAllowedAt(null, 0, 0), Is.True);
    }
}
