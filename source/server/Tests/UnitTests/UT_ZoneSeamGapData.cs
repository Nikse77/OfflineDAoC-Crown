using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-05: the central band of a zone crossing belongs to the single walkable gap the bot
    /// walks through, not to the union of every crossing the seam file lists for the border. These tests
    /// read the installed seam data only; they neither change it nor the navmeshes.
    /// </summary>
    [TestFixture]
    public sealed class UT_ZoneSeamGapData
    {
        [Test]
        public void EmainToBreifineUsesTheBandOfTheMainGap()
        {
            string path = SeamFile();
            AutonomousZoneSeams.Crossing[] crossings = ReadEither(path, 200, 211, 212);
            if (crossings == null) Assert.Ignore("211>212 seam data is missing");
            AutonomousZoneItinerary.SeamGap[] gaps = AutonomousZoneItinerary.BuildSeamGaps(crossings);

            AutonomousZoneItinerary.SeamGap gap = Array.Find(gaps,
                g => (g.InsideArea == 21922 && g.OutsideArea == 62732) ||
                     (g.InsideArea == 62732 && g.OutsideArea == 21922));
            Assert.That(gap.Crossings, Is.Not.Null, "the main 21922>62732 gap is missing");
            Assert.That(gap.Low, Is.EqualTo(354_336f));
            Assert.That(gap.High, Is.EqualTo(385_504f));
            Assert.That(gap.CentralLow, Is.EqualTo(362_128f));
            Assert.That(gap.CentralHigh, Is.EqualTo(377_712f));
            Assert.That(gap.IsCentral(384_224f, ZAt(gap, 384_224f)), Is.False);
            Assert.That(gap.IsCentral(369_920f, ZAt(gap, 369_920f)), Is.True);
        }

        [Test]
        public void HomeAlbToZoneTwoUsesTheBandOfTheMainGap()
        {
            string path = SeamFile();
            AutonomousZoneSeams.Crossing[] crossings = ReadEither(path, 1, 11, 0);
            if (crossings == null) Assert.Ignore("11>0 seam data is missing");
            AutonomousZoneItinerary.SeamGap[] gaps = AutonomousZoneItinerary.BuildSeamGaps(crossings);

            AutonomousZoneItinerary.SeamGap gap = Array.Find(gaps,
                g => (g.InsideArea == 63941 && g.OutsideArea == 51653) ||
                     (g.InsideArea == 51653 && g.OutsideArea == 63941));
            Assert.That(gap.Crossings, Is.Not.Null, "the main 63941>51653 gap is missing");
            Assert.That(gap.Low, Is.EqualTo(583_456f));
            Assert.That(gap.High, Is.EqualTo(586_720f));
            Assert.That(gap.CentralLow, Is.EqualTo(584_272f));
            Assert.That(gap.CentralHigh, Is.EqualTo(585_904f));
            Assert.That(gap.IsCentral(583_584f, ZAt(gap, 583_584f)), Is.False);
            Assert.That(gap.IsCentral(585_088f, ZAt(gap, 585_088f)), Is.True);
        }

        private static float ZAt(AutonomousZoneItinerary.SeamGap gap, float along) =>
            gap.Crossings.OrderBy(c => MathF.Abs(c.Along - along)).First().InsideZ;

        private static AutonomousZoneSeams.Crossing[] ReadEither(string path, ushort region, ushort from, ushort to) =>
            ReadCrossings(path, region, from, to) ?? ReadCrossings(path, region, to, from);

        private static AutonomousZoneSeams.Crossing[] ReadCrossings(string path, ushort region, ushort from, ushort to)
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement regions = document.RootElement.GetProperty("regions");
            if (!regions.TryGetProperty(region.ToString(), out JsonElement edges)) return null;
            foreach (JsonElement edge in edges.EnumerateArray())
            {
                if (edge.GetProperty("from").GetUInt16() != from || edge.GetProperty("to").GetUInt16() != to)
                    continue;
                var points = new List<AutonomousZoneSeams.Crossing>();
                foreach (JsonElement point in edge.GetProperty("points").EnumerateArray())
                    points.Add(new AutonomousZoneSeams.Crossing(point[0].GetSingle(), point[1].GetSingle(),
                        point[2].GetSingle(),
                        point.GetArrayLength() > 4 ? point[3].GetInt32() : -1,
                        point.GetArrayLength() > 4 ? point[4].GetInt32() : -1));
                return points.ToArray();
            }
            return null;
        }

        private static string SeamFile()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            if (!string.IsNullOrEmpty(root))
            {
                string installed = Path.Combine(root, "navmesh", "seams.json");
                if (File.Exists(installed)) return installed;
            }
            string[] candidates =
            [
                Path.Combine(Environment.CurrentDirectory, "navmesh", "seams.json"),
                Path.Combine(TestContext.CurrentContext.TestDirectory, "navmesh", "seams.json"),
            ];
            foreach (string candidate in candidates)
                if (File.Exists(candidate)) return candidate;
            Assert.Ignore("navmesh/seams.json not found; set OFFLINE_DAOC_NAV_ROOT to the runtime/server folder");
            return null;
        }
    }
}
