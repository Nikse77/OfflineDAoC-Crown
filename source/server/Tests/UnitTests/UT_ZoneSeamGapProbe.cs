using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-05: probes for the per-gap central band on the installed meshes. Read only.
    /// Run explicitly with OFFLINE_DAOC_NAV_ROOT pointing at the installed playable/runtime/server folder.
    /// </summary>
    [TestFixture, Explicit("Requires the installed navmeshes and database"), NonParallelizable]
    public sealed class UT_ZoneSeamGapProbe
    {
        [Test]
        public void EmainToDunBolgChoosesTheCentralBandOfItsGap()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            Assume.That(root, Is.Not.Null.And.Not.Empty);
            string previous = Environment.CurrentDirectory;
            var loaded = new List<Zone>();
            try
            {
                Environment.CurrentDirectory = root;
                using var db = new SQLiteConnection(
                    $"Data Source={Path.GetFullPath("../data/opendaoc.sqlite3.db")};Read Only=True;Pooling=False;");
                db.Open();
                List<Zone> zones = ReadZones(db, 200);
                foreach (Zone zone in zones)
                {
                    LocalPathfindingMgr.LoadNavMesh(zone);
                    loaded.Add(zone);
                }

                var nav = PathfindingProvider.LocalPathfindingMgr;
                Zone from = zones.Single(zone => zone.ID == 211);
                Zone to = zones.Single(zone => zone.ID == 212);
                Vector3 goal = ReadKeep(db, 102);
                Vector3 start = new(362_863f, 390_065f, 0f);
                var trace = new List<string>();
                Assert.That(AutonomousNavigationSurface.TryFloor(nav, from, start, out start), Is.True,
                    "no navmesh floor at Dairaron's start");
                trace.Add($"start floor {start.X:0},{start.Y:0},{start.Z:0}");

                bool ok = AutonomousZoneItinerary.ProbeNextStep(zones, 200, from, to, start, goal, nav,
                    out AutonomousZoneBoundaryRouting.Step step, trace);
                TestContext.Progress.WriteLine(string.Join(Environment.NewLine, trace));
                Assert.That(ok, Is.True, "no zone step toward Dun Bolg");
                Assert.That(step.Inside.Y, Is.InRange(362_128f, 377_712f),
                    $"crossing y={step.Inside.Y:0} is outside the centre of the main 211>212 gap");
            }
            finally
            {
                foreach (Zone zone in loaded) LocalPathfindingMgr.UnloadNavMesh(zone);
                Environment.CurrentDirectory = previous;
            }
        }

        [Test]
        public void HomeAlbToZoneTwoChoosesTheCentralBandOfItsGap()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            Assume.That(root, Is.Not.Null.And.Not.Empty);
            string previous = Environment.CurrentDirectory;
            var loaded = new List<Zone>();
            try
            {
                Environment.CurrentDirectory = root;
                using var db = new SQLiteConnection(
                    $"Data Source={Path.GetFullPath("../data/opendaoc.sqlite3.db")};Read Only=True;Pooling=False;");
                db.Open();
                List<Zone> zones = ReadZones(db, 1);
                foreach (Zone zone in zones)
                {
                    LocalPathfindingMgr.LoadNavMesh(zone);
                    loaded.Add(zone);
                }

                var nav = PathfindingProvider.LocalPathfindingMgr;
                Zone from = zones.Single(zone => zone.ID == 11);
                Zone to = zones.Single(zone => zone.ID == 2);
                Vector3 start = new(585_335f, 474_273f, 2_704f);
                Vector3 goal = new(508_558f, 477_204f, 2_329f);
                var trace = new List<string>();
                bool ok = AutonomousZoneItinerary.ProbeNextStep(zones, 1, from, to, start, goal, nav,
                    out AutonomousZoneBoundaryRouting.Step step, trace);
                TestContext.Progress.WriteLine(string.Join(Environment.NewLine, trace));
                Assert.That(ok, Is.True, "no zone step from 11 to 2");
                Assert.That(step.Inside.X, Is.InRange(584_272f, 585_904f),
                    $"crossing x={step.Inside.X:0} is outside the centre of the main 11>0 gap");
            }
            finally
            {
                foreach (Zone zone in loaded) LocalPathfindingMgr.UnloadNavMesh(zone);
                Environment.CurrentDirectory = previous;
            }
        }

        private static List<Zone> ReadZones(SQLiteConnection db, ushort region)
        {
            var zones = new List<Zone>();
            using var command = db.CreateCommand();
            command.CommandText = "select ZoneID,OffsetX,OffsetY,Width,Height from Zones where RegionID=@region";
            command.Parameters.AddWithValue("@region", region);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                ushort id = (ushort)reader.GetInt32(0);
                zones.Add(new Zone(null, id, $"zone{id}", reader.GetInt32(1) * 8192, reader.GetInt32(2) * 8192,
                    reader.GetInt32(3) * 8192, reader.GetInt32(4) * 8192, id, false, 0, false, 0, 0, 0, 0, 0));
            }
            return zones;
        }

        private static Vector3 ReadKeep(SQLiteConnection db, int keepId)
        {
            using var command = db.CreateCommand();
            command.CommandText = "select X,Y,Z from [Keep] where KeepID=@id";
            command.Parameters.AddWithValue("@id", keepId);
            using var reader = command.ExecuteReader();
            Assert.That(reader.Read(), Is.True, $"keep {keepId} row is missing");
            return new Vector3(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
        }
    }
}
