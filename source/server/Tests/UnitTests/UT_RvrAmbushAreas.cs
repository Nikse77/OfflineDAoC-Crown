using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-25: the patrol zone of a stealth class on its own is one of six rectangles, one for each wall that closes the entry
    /// area of a portal keep (docs/FRONTIER-GATES.md): as long as the wall, 4,000 units to each side of it; any bot may be given any of
    /// the six, the one that holds the fewest bots of its realm.
    /// </summary>
    [TestFixture]
    public class UT_RvrAmbushAreas
    {
        // The Zones table: the origin of a zone is OffsetX/OffsetY cells of 8,192 units, and a frontier zone is eight cells wide.
        private const float ZoneSize = 8 * 8192f;
        private static readonly Dictionary<(ushort Region, ushort Zone), Vector2> ZoneOrigins = new()
        {
            [(200, 214)] = new(51 * 8192f, 35 * 8192f),
            [(100, 115)] = new(72 * 8192f, 70 * 8192f),
            [(1, 15)] = new(73 * 8192f, 35 * 8192f),
        };

        // The portal keep each rectangle's wall closes (the Keep table), in the order of AutonomousRvrAmbushAreas.All.
        private static readonly Vector2[] PortalKeeps =
        [
            new(474129, 295207), new(475844, 343696), new(596157, 581610), new(596372, 631373), new(605589, 293789), new(655269, 293142),
        ];

        [Test]
        public void ThereAreSixRectanglesTwoInEachPortalZone()
        {
            AutonomousRvrAmbushAreas.Area[] all = AutonomousRvrAmbushAreas.All;

            Assert.That(all, Has.Length.EqualTo(6));
            Assert.That(all.Select(area => area.Index), Is.EqualTo(Enumerable.Range(0, 6)));
            Assert.That(all.GroupBy(area => (area.Region, area.Zone)).ToDictionary(g => g.Key, g => g.Count()),
                Is.EqualTo(new Dictionary<(ushort, ushort), int> { [(200, 214)] = 2, [(100, 115)] = 2, [(1, 15)] = 2 }));
            Assert.That(all.Select(area => area.PointsZone).Distinct().Count(), Is.EqualTo(6), "each rectangle keeps its points under a zone number of its own");
            Assert.That(AutonomousRvrAmbushAreas.HalfDepth, Is.EqualTo(4_000f));
        }

        [Test]
        public void TheSyntheticPointZonesAreRecognized()
        {
            Assert.That(AutonomousRvrAmbushAreas.IsAmbushPointsZone(9_000), Is.True);
            Assert.That(AutonomousRvrAmbushAreas.IsAmbushPointsZone(9_005), Is.True);
            Assert.That(AutonomousRvrAmbushAreas.IsAmbushPointsZone(214), Is.False);
            Assert.That(AutonomousRvrAmbushAreas.IsAmbushPointsZone(8_999), Is.False);
        }

        [Test]
        public void EveryRectangleLiesInsideItsZone()
        {
            foreach (AutonomousRvrAmbushAreas.Area area in AutonomousRvrAmbushAreas.All)
            {
                Vector2 origin = ZoneOrigins[(area.Region, area.Zone)];
                foreach (Vector2 corner in area.Corners())
                {
                    Assert.That(corner.X, Is.InRange(origin.X, origin.X + ZoneSize), $"{area.Name}: corner X");
                    Assert.That(corner.Y, Is.InRange(origin.Y, origin.Y + ZoneSize), $"{area.Name}: corner Y");
                }
            }
        }

        [Test]
        public void TheWallCutsEveryRectangleInTwoHalvesAndTheFrontierSideIsAwayFromThePortalKeep()
        {
            for (int i = 0; i < AutonomousRvrAmbushAreas.All.Length; i++)
            {
                AutonomousRvrAmbushAreas.Area area = AutonomousRvrAmbushAreas.All[i];
                Vector2 frontier = area.World(0, 3_999), entry = area.World(0, -3_999);

                Assert.That(area.Contains(area.Gate.X, area.Gate.Y), Is.True, $"{area.Name}: the gate is in the middle");
                Assert.That(area.Contains(frontier.X, frontier.Y) && area.Local(frontier.X, frontier.Y).Across > 0, Is.True, $"{area.Name}: frontier half");
                Assert.That(area.Contains(entry.X, entry.Y) && area.Local(entry.X, entry.Y).Across < 0, Is.True, $"{area.Name}: entry half");
                foreach (float across in new[] { 4_001f, -4_001f })
                    Assert.That(area.Contains(area.World(0, across).X, area.World(0, across).Y), Is.False, $"{area.Name}: {across} across is outside");
                Assert.That(area.Contains(area.World(area.HalfLength - 1, 0).X, area.World(area.HalfLength - 1, 0).Y), Is.True, area.Name);
                Assert.That(area.Contains(area.World(area.HalfLength + 1, 0).X, area.World(area.HalfLength + 1, 0).Y), Is.False, area.Name);

                // the portal keep stands on the entry side: it is behind the wall as seen from the open frontier
                Vector2 toKeep = PortalKeeps[i] - new Vector2(area.Gate.X, area.Gate.Y);
                Assert.That(Vector2.Dot(toKeep, area.Outward), Is.LessThan(0), $"{area.Name}: the portal keep is on the entry side");
                Assert.That(Math.Abs(Vector2.Dot(area.Along, area.Outward)), Is.LessThan(1e-4f), $"{area.Name}: the two axes are at right angles");
            }
        }

        [Test]
        public void TheCandidateGridCoversBothHalvesEquallyAndKeepsAwayFromTheWall()
        {
            foreach (AutonomousRvrAmbushAreas.Area area in AutonomousRvrAmbushAreas.All)
            {
                var grid = AutonomousRvrAmbushAreas.GridPoints(area, 9, 7).ToList();

                Assert.That(grid, Has.Count.EqualTo(9 * 2 * 7));
                Assert.That(grid.All(g => area.Contains(g.Point.X, g.Point.Y)), Is.True, area.Name);
                Assert.That(grid.Count(g => g.FrontierSide), Is.EqualTo(grid.Count(g => !g.FrontierSide)), area.Name);
                Assert.That(grid.All(g => Math.Abs(area.Local(g.Point.X, g.Point.Y).Across) >= AutonomousRvrAmbushAreas.WallClearance),
                    Is.True, $"{area.Name}: no candidate in the wall's own footprint");
                Assert.That(grid.All(g => g.FrontierSide == area.Local(g.Point.X, g.Point.Y).Across > 0), Is.True, area.Name);
            }
        }

        [Test]
        public void OnlyTheControllersOwnForceIdMarksABotOnItsOwn()
        {
            Assert.That(AutonomousRvrAmbushAreas.TryGetSoloBotId("rvr-18161", out long id), Is.True);
            Assert.That(id, Is.EqualTo(18161));
            Assert.That(AutonomousRvrAmbushAreas.TryGetSoloBotId("albion-3fdd74-049", out _), Is.False, "a group's id starts with its realm");
            Assert.That(AutonomousRvrAmbushAreas.TryGetSoloBotId("rvr-keep-104", out _), Is.False, "an objective id is not a force id");
            Assert.That(AutonomousRvrAmbushAreas.TryGetSoloBotId("rvr-roam-104", out _), Is.False);
            Assert.That(AutonomousRvrAmbushAreas.TryGetSoloBotId("rvr-", out _), Is.False);
            Assert.That(AutonomousRvrAmbushAreas.TryGetSoloBotId("rvr-12x", out _), Is.False);
            Assert.That(AutonomousRvrAmbushAreas.TryGetSoloBotId(null, out _), Is.False);
        }

        [Test]
        public void TheNextPointOfARectangleIsAnyPointFarEnoughFromTheLastOneNotAlwaysTheFarthest()
        {
            // The zones' spacing is 10,000, longer than a rectangle (about 5,000 by 8,000): with it no point would be far enough and the
            // bot would always take the farthest one, back and forth between two corners.
            var distance = new Dictionary<string, double> { ["near"] = 1_000, ["middle"] = 3_000, ["far"] = 9_000 };
            string[] points = [.. distance.Keys];

            Assert.That(AutonomousRvrPatrolSpacing.Choose(points, point => distance[point]), Is.EqualTo("far"));

            var seen = new HashSet<string>();
            for (int seed = 0; seed < 40; seed++)
                seen.Add(AutonomousRvrPatrolSpacing.Choose(points, point => distance[point], new Random(seed),
                    AutonomousRvrAmbushAreas.MinimumPointSpacing));
            Assert.That(seen, Is.EquivalentTo(new[] { "middle", "far" }), "any point at least 2,500 away, never the one next to the last");
        }

        [Test]
        public void OnlyThePointsOfARectangleAreAmbushPoints()
        {
            Assert.That(AutonomousRvrAmbushAreas.IsAmbushPoint("rvr-ambush-3-7"), Is.True);
            Assert.That(AutonomousRvrAmbushAreas.IsAmbushPoint("rvr-camp-patrol-200-214-3"), Is.False);
            Assert.That(AutonomousRvrAmbushAreas.IsAmbushPoint("rvr-roam-104"), Is.False);
            Assert.That(AutonomousRvrAmbushAreas.IsAmbushPoint("rvr-keep-104"), Is.False);
            Assert.That(AutonomousRvrAmbushAreas.IsAmbushPoint(null), Is.False);
        }

        [Test]
        public void ABotIsNotGivenTheRectanglesOfItsOwnRealmsFrontier()
        {
            // Owner 2026-11-25, "per il momento": Albion not Hadrian's Wall (region 1), Midgard not Odin's Gate (region 100), Hibernia not
            // Emain Macha (region 200). The rectangles: 0 and 1 are in Emain, 2 and 3 in Odin, 4 and 5 in Hadrian.
            Assert.That(AutonomousRvrAmbushAreas.ExcludeOwnFrontier, Is.True);
            Assert.That(AutonomousRvrAmbushAreas.AllowedFor(eRealm.Albion).Select(area => area.Index), Is.EqualTo(new[] { 0, 1, 2, 3 }));
            Assert.That(AutonomousRvrAmbushAreas.AllowedFor(eRealm.Midgard).Select(area => area.Index), Is.EqualTo(new[] { 0, 1, 4, 5 }));
            Assert.That(AutonomousRvrAmbushAreas.AllowedFor(eRealm.Hibernia).Select(area => area.Index), Is.EqualTo(new[] { 2, 3, 4, 5 }));

            var own = new Dictionary<eRealm, ushort> { [eRealm.Albion] = 1, [eRealm.Midgard] = 100, [eRealm.Hibernia] = 200 };
            long[] bots = Enumerable.Range(0, 60).Select(i => 9_500_000L + i).ToArray();
            try
            {
                foreach ((eRealm realm, ushort region) in own)
                    foreach (long id in bots)
                    {
                        AutonomousRvrAmbushAreas.Release(id);
                        Assert.That(AutonomousRvrAmbushAreas.AssignFor(id, realm, 1_000, new Random((int)id)).Region, Is.Not.EqualTo(region), $"{realm} bot {id}");
                    }
            }
            finally
            {
                foreach (long id in bots) AutonomousRvrAmbushAreas.Release(id);
            }
        }

        [Test]
        public void ABotIsGivenTheAllowedRectangleWithTheFewestBotsOfItsRealmAndKeepsIt()
        {
            long[] albion = Enumerable.Range(0, 4).Select(i => 9_100_000L + i).ToArray();
            long[] midgard = Enumerable.Range(0, 4).Select(i => 9_200_000L + i).ToArray();
            try
            {
                var given = albion.Select(id => AutonomousRvrAmbushAreas.AssignFor(id, eRealm.Albion, 1_000, new Random(1)).Index).ToArray();
                Assert.That(given, Is.EquivalentTo(new[] { 0, 1, 2, 3 }), "four bots of a realm take its four rectangles, one each");

                // the bots of another realm do not count: four Midgard bots again take their four, whatever Albion holds
                var other = midgard.Select(id => AutonomousRvrAmbushAreas.AssignFor(id, eRealm.Midgard, 1_000, new Random(2)).Index).ToArray();
                Assert.That(other, Is.EquivalentTo(new[] { 0, 1, 4, 5 }));

                Assert.That(AutonomousRvrAmbushAreas.AssignFor(albion[3], eRealm.Albion, 2_000, new Random(3)).Index, Is.EqualTo(given[3]),
                    "a bot keeps its rectangle");
            }
            finally
            {
                foreach (long id in albion.Concat(midgard)) AutonomousRvrAmbushAreas.Release(id);
            }
        }

        [Test]
        public void ARectangleFreedByABotThatLeavesIsTheNextBotsOfThatRealm()
        {
            long[] bots = Enumerable.Range(0, 4).Select(i => 9_300_000L + i).ToArray();
            const long newcomer = 9_300_100;
            try
            {
                var given = bots.Select(id => AutonomousRvrAmbushAreas.AssignFor(id, eRealm.Hibernia, 1_000, new Random(4)).Index).ToArray();

                AutonomousRvrAmbushAreas.Release(bots[2]);

                Assert.That(AutonomousRvrAmbushAreas.AssignFor(newcomer, eRealm.Hibernia, 2_000, new Random(5)).Index, Is.EqualTo(given[2]),
                    "the freed rectangle is the one with the fewest bots");
            }
            finally
            {
                foreach (long id in bots.Append(newcomer)) AutonomousRvrAmbushAreas.Release(id);
            }
        }

        [Test]
        public void ABotThatGetsAGroupOrAnotherTaskFreesItsRectangle()
        {
            // AutonomousRvrEventLayer.RemoveForce is what the controller calls with the bot's own force id when it joins a group or
            // leaves RvR.
            long[] bots = Enumerable.Range(0, 4).Select(i => 9_400_000L + i).ToArray();
            const long newcomer = 9_400_100;
            try
            {
                var given = bots.Select(id => AutonomousRvrAmbushAreas.AssignFor(id, eRealm.Albion, 1_000, new Random(6)).Index).ToArray();

                AutonomousRvrEventLayer.RemoveForce($"rvr-{bots[3]}");

                Assert.That(AutonomousRvrAmbushAreas.AssignFor(newcomer, eRealm.Albion, 2_000, new Random(7)).Index, Is.EqualTo(given[3]));
            }
            finally
            {
                foreach (long id in bots.Append(newcomer)) AutonomousRvrAmbushAreas.Release(id);
            }
        }

        [Test]
        public void AnAmbusherArrivesWithin300AndPausesOnlyWhileHidden()
        {
            Assert.That(AutonomousRvrAmbushAreas.ArrivalRadius, Is.EqualTo(300));
            Assert.That(AutonomousRvrAmbushAreas.PatrolPauseMilliseconds, Is.EqualTo(45_000));
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousRvrAmbushAreas.PausesAtPoint(true, true, true, true, false), Is.True);
                Assert.That(AutonomousRvrAmbushAreas.PausesAtPoint(true, true, false, true, false), Is.False, "not stealthed");
                Assert.That(AutonomousRvrAmbushAreas.PausesAtPoint(true, true, true, false, false), Is.False, "not at the point");
                Assert.That(AutonomousRvrAmbushAreas.PausesAtPoint(true, true, true, true, true), Is.False, "in fight");
                Assert.That(AutonomousRvrAmbushAreas.PausesAtPoint(true, false, true, true, false), Is.False, "not solo");
                Assert.That(AutonomousRvrAmbushAreas.PausesAtPoint(false, true, true, true, false), Is.False,
                    "not a rectangle point");
            });
        }
    }
}
