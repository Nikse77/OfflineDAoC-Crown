using System;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-21: an RvR party route in a frontier zone keeps 1,000 units from the big borders of the walkable ground
    /// (<see cref="AutonomousFrontierBorder"/>). The parts that do not need a mesh are covered here: the file, the distance of a cell, the exempt
    /// ellipses and the choice of the point that keeps the margin. The mesh re-projection and the line-of-sight check need a loaded mesh.
    /// </summary>
    [TestFixture]
    public class UT_FrontierBorder
    {
        // A 2 x 2 grid of 256-unit cells at (1000, 2000): west column 0 and 1000 units from a border, east column off the mesh and 80.
        private static string Json(string data = null) =>
            "{\"version\":1,\"grid\":2,\"unit\":8,\"zones\":{\"214\":{\"region\":200,\"x\":1000,\"y\":2000,\"cell\":256,\"data\":\"" +
            (data ?? Convert.ToBase64String(new byte[] { 0, 125, 255, 10 })) +
            "\",\"exempt\":[[1200,2200,100,50]]}}}";

        [Test]
        public void TheFileGivesTheCornerTheCellsAndTheExemptEllipses()
        {
            var fields = AutonomousFrontierBorder.Parse(Json());
            AutonomousFrontierBorder.ZoneField field = fields[214];
            Assert.That(field.Region, Is.EqualTo(200));
            Assert.That(field.X, Is.EqualTo(1000));
            Assert.That(field.Cell, Is.EqualTo(256));
            Assert.That(field.Exempt, Has.Length.EqualTo(1));
        }

        [Test]
        public void ADistanceIsOneByteOfEightUnitsAndTheCellIsTheOneThePointFallsIn()
        {
            AutonomousFrontierBorder.ZoneField field = AutonomousFrontierBorder.Parse(Json())[214];
            Assert.That(AutonomousFrontierBorder.DistanceAt(field, 1100, 2100), Is.EqualTo(0f), "north west cell");
            Assert.That(AutonomousFrontierBorder.DistanceAt(field, 1300, 2100), Is.EqualTo(1000f), "north east cell: 125 x 8");
            Assert.That(AutonomousFrontierBorder.DistanceAt(field, 1100, 2300), Is.Null, "255 is off the mesh");
            Assert.That(AutonomousFrontierBorder.DistanceAt(field, 1300, 2300), Is.EqualTo(80f), "south east cell: 10 x 8");
        }

        [Test]
        public void APointOutsideTheGridHasNoDistance()
        {
            AutonomousFrontierBorder.ZoneField field = AutonomousFrontierBorder.Parse(Json())[214];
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
        public void OnlyTheInsideOfAnEllipseIsExempt(float x, float y, bool expected)
        {
            AutonomousFrontierBorder.ZoneField field = AutonomousFrontierBorder.Parse(Json())[214];
            Assert.That(AutonomousFrontierBorder.IsExempt(field, x, y), Is.EqualTo(expected));
        }

        [Test]
        public void TheNearestPointThatKeepsTheMarginIsChosenFirst()
        {
            // A border along x = 0: the distance of a point is its x. From x = 500 the first ring of 128 units that reaches 1,000 is the one of
            // 512 (500 + 512 = 1,012), straight east.
            Assert.That(AutonomousFrontierBorder.TryChoose((x, y) => x, 500, 7_000, out float chosenX, out float chosenY), Is.True);
            Assert.That(chosenX, Is.EqualTo(1_012f).Within(1f));
            Assert.That(chosenY, Is.EqualTo(7_000f).Within(1f));
        }

        [Test]
        public void NoPointIsChosenWhenNoneWithinReachKeepsTheMargin()
        {
            Assert.That(AutonomousFrontierBorder.TryChoose((x, y) => 500f, 0, 0, out _, out _), Is.False, "a bottleneck: 500 everywhere");
            // The margin is 1,000 and a point may move 1,500: from x = -600 east, 1,500 is x = 900.
            Assert.That(AutonomousFrontierBorder.TryChoose((x, y) => x, -600, 0, out _, out _), Is.False);
        }

        [Test]
        public void APointOffTheMeshIsNeverChosen()
        {
            // Only the west half is on the mesh and 2,000 from the border: the point moves west, never into the gap.
            Assert.That(AutonomousFrontierBorder.TryChoose((x, y) => x < 0 ? 2_000f : (float?)null, 300, 0, out float chosenX, out _), Is.True);
            Assert.That(chosenX, Is.LessThan(0));
        }

        [Test]
        public void TheMarginAndTheReachAreTheOwnersNumbers()
        {
            Assert.That(AutonomousFrontierBorder.Margin, Is.EqualTo(1_000f));
            Assert.That(AutonomousFrontierBorder.MaxMove, Is.EqualTo(1_500f));
        }
    }
}
