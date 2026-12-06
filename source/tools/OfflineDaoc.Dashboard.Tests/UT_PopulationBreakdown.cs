using System.Linq;
using NUnit.Framework;
using OfflineDaoc.Launcher;

namespace DOL.UnitTests
{
    /// <summary>
    /// The Active Population summary (owner 2026-12-02): one row per Bot Goals band, the online bots
    /// split by their active goal, parked bots counted separately and offline bots in their own column.
    /// </summary>
    [TestFixture]
    public class UT_PopulationBreakdown
    {
        [Test]
        public void OnlineBotsAreSplitByBandAndGoalAndParkedAndOfflineStaySeparate()
        {
            PopulationBot[] bots =
            {
                Bot(5, "GroupPve"),
                Bot(8, "SoloPve"),
                Bot(18, "Battleground"),
                Bot(22, "GroupPve"),
                Bot(27, "SoloPve"),
                Bot(31, "Battleground"),
                Bot(40, "GroupPve", online: false, parked: true),
                Bot(45, "SoloPve", online: false, parked: true),
                Bot(47, "RvR"),
                Bot(36, "SoloPve", online: false),
                Bot(50, "RvR"),
                Bot(50, "SoloPve", online: false),
                Bot(50, "Mystery"),
                Bot(50, "", online: false),
                Bot(50, "RvR", deleted: true),
                Bot(50, "RvR", parked: true),
            };

            var rows = PopulationBreakdown.Build(bots);

            Assert.That(rows.Select(row => row.Band), Is.EqualTo(new[]
            {
                "1–14", "15–19", "20–24", "25–29", "30–35", "36–49", "50", "TOTAL",
            }));
            AssertRow(rows[0], "1–14", solo: 1, group: 1, rvr: 0, bg: 0, parked: 0, offline: 0, other: 0);
            AssertRow(rows[1], "15–19", solo: 0, group: 0, rvr: 0, bg: 1, parked: 0, offline: 0, other: 0);
            AssertRow(rows[2], "20–24", solo: 0, group: 1, rvr: 0, bg: 0, parked: 0, offline: 0, other: 0);
            AssertRow(rows[3], "25–29", solo: 1, group: 0, rvr: 0, bg: 0, parked: 0, offline: 0, other: 0);
            AssertRow(rows[4], "30–35", solo: 0, group: 0, rvr: 0, bg: 1, parked: 0, offline: 0, other: 0);
            AssertRow(rows[5], "36–49", solo: 0, group: 0, rvr: 1, bg: 0, parked: 2, offline: 1, other: 0);
            AssertRow(rows[6], "50", solo: 0, group: 0, rvr: 1, bg: 0, parked: 1, offline: 2, other: 1);
            AssertRow(rows[7], "TOTAL", solo: 2, group: 2, rvr: 2, bg: 2, parked: 3, offline: 3, other: 1);
            Assert.That(rows[7].Total, Is.EqualTo(15));
        }

        [TestCase(1, "1–14")]
        [TestCase(14, "1–14")]
        [TestCase(15, "15–19")]
        [TestCase(19, "15–19")]
        [TestCase(20, "20–24")]
        [TestCase(25, "25–29")]
        [TestCase(30, "30–35")]
        [TestCase(36, "36–49")]
        [TestCase(49, "36–49")]
        [TestCase(50, "50")]
        public void BandSelectionUsesTheSameBandsAsTheSummary(int level, string expected)
        {
            Assert.That(PopulationBreakdown.BandOf(level), Is.EqualTo(expected));
        }

        [Test]
        public void ABotBeingDeletedIsNotCounted()
        {
            var rows = PopulationBreakdown.Build(new[]
            {
                Bot(10, "SoloPve", deleted: true),
                Bot(10, "SoloPve"),
            });

            Assert.That(rows.Single(row => row.Band == "1–14").SoloPve, Is.EqualTo(1));
            Assert.That(rows.Single(row => row.Band == "TOTAL").Total, Is.EqualTo(1));
        }

        private static void AssertRow(PopulationBreakdownRow row, string band, int solo, int group, int rvr, int bg,
            int parked, int offline, int other)
        {
            Assert.Multiple(() =>
            {
                Assert.That(row.Band, Is.EqualTo(band));
                Assert.That(row.SoloPve, Is.EqualTo(solo));
                Assert.That(row.GroupPve, Is.EqualTo(group));
                Assert.That(row.RvR, Is.EqualTo(rvr));
                Assert.That(row.Battleground, Is.EqualTo(bg));
                Assert.That(row.Parked, Is.EqualTo(parked));
                Assert.That(row.Offline, Is.EqualTo(offline));
                Assert.That(row.Other, Is.EqualTo(other));
                Assert.That(row.Total, Is.EqualTo(solo + group + rvr + bg + parked + offline + other));
            });
        }

        private static PopulationBot Bot(int level, string kind, bool online = true, bool parked = false, bool deleted = false) =>
            new(level, kind, online, parked, deleted);
    }
}
