using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Tool (read only): the zone-step planner walked leg by leg from the three spots where the 2026-11-07 overnight run saw bots
/// turn back at a zone seam (AUTONOMOUS_ZONE_SEAM_CYCLE), with the trace of the first leg.
/// Env: OFFLINE_DAOC_NAV_ROOT (an install's runtime/server folder), OFFLINE_DAOC_PROOF_OUT (report file).
/// </summary>
[Explicit("Read-only installed navmesh probe: zone seam cycles of 2026-11-07"), NonParallelizable]
public class UT_SeamCycleRoutes
{
    [Test]
    public void TheZoneStepsFromTheStuckSpotsWalkedLegByLeg()
    {
        string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
        string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
        Assume.That(root != null && output != null);
        string previous = Environment.CurrentDirectory;
        var lines = new List<string>();
        var loaded = new List<Zone>();
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(LocalPathfindingMgr).Assembly,
                (name, asm, search) => name == "lib/Detour" ? NativeLibrary.Load(Path.Combine(root, "lib", "Detour.dll")) : IntPtr.Zero);
            Environment.CurrentDirectory = root;
            using var db = new SQLiteConnection($"Data Source={Path.GetFullPath("../data/opendaoc.sqlite3.db")};Read Only=True;Pooling=False;");
            db.Open();
            var nav = PathfindingProvider.LocalPathfindingMgr;
            var cases = new (ushort Region, eRealm Realm, Vector3 Goal, (string Label, Vector3 Start)[] Starts)[]
            {
                (1, eRealm.Albion, new Vector3(620918, 370451, 6137), new[]
                {
                    ("stuck in Camelot Hills", new Vector3(586528, 483392, 2549)),
                    ("stuck in Forest Sauvage", new Vector3(586528, 483264, 2640)),
                    ("Castle Sauvage rendezvous (zone 11)", new Vector3(586044, 477221, 2624)),
                    ("Castle Sauvage gate (zone 11)", new Vector3(585685, 475450, 2602)),
                    ("zone 11 middle", new Vector3(600000, 450000, 3500)),
                    ("zone 11 north", new Vector3(605000, 425000, 5000)),
                }),
                (100, eRealm.Midgard, new Vector3(702552, 628648, 4401), new[]
                {
                    ("stuck in Vale of Mularn", new Vector3(763680, 671808, 6160)),
                    ("stuck in Uppland", new Vector3(763680, 671680, 6205)),
                }),
                (200, eRealm.Hibernia, new Vector3(333352, 420657, 5208), new[]
                {
                    ("stuck in Lough Derg", new Vector3(384960, 486688, 5480)),
                    ("stuck in Valley of Bri Leith", new Vector3(385088, 486688, 5518)),
                }),
            };
            foreach (var c in cases)
            {
                Region region = (Region)typeof(UT_AuditedDungeonInstalledMesh)
                    .GetMethod("BuildRegion", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { db, (int)c.Region, loaded });
                Zone goalZone = region.GetZone((int)c.Goal.X, (int)c.Goal.Y);
                lines.Add($"== region {c.Region}: goal {c.Goal:0} zone {goalZone?.ID} {goalZone?.Description}");
                foreach (var (label, start) in c.Starts)
                {
                    Vector3 cursor = start;
                    Zone cursorZone = region.GetZone((int)cursor.X, (int)cursor.Y);
                    var seen = new List<string>();
                    for (int leg = 0; leg < 10; leg++)
                    {
                        lines.Add($"  [{label}] leg {leg}: at {cursor:0} zone {cursorZone?.ID} {cursorZone?.Description}");
                        if (cursorZone == goalZone) { lines.Add("      reached the goal zone"); break; }
                        bool ok = AutonomousZoneItinerary.TryNextStep(region, cursorZone, goalZone, cursor, c.Goal, nav, out var step,
                            zone => AutonomousRealmBoundary.Allows(c.Realm, c.Region, zone.ID));
                        if (!ok) { lines.Add($"      NO STEP from zone {cursorZone?.ID}"); break; }
                        lines.Add($"      step inside {step.Inside:0} -> outside {step.Outside:0}");
                        string key = $"{(int)step.Inside.X},{(int)step.Inside.Y}>{(int)step.Outside.X},{(int)step.Outside.Y}";
                        if (seen.Contains(key)) { lines.Add("      the same step again - a cycle"); break; }
                        seen.Add(key);
                        cursor = step.Outside;
                        cursorZone = region.GetZone((int)cursor.X, (int)cursor.Y);
                    }

                    var trace = new List<string>();
                    Zone first = region.GetZone((int)start.X, (int)start.Y);
                    AutonomousZoneItinerary.ProbeNextStep(region.Zones, c.Region, first, goalZone, start, c.Goal, nav, out _, trace,
                        zone => AutonomousRealmBoundary.Allows(c.Realm, c.Region, zone.ID));
                    foreach (string line in trace)
                        lines.Add("      TRACE " + line);
                }
            }
        }
        finally
        {
            foreach (var z in loaded) LocalPathfindingMgr.UnloadNavMesh(z);
            Environment.CurrentDirectory = previous;
        }
        File.WriteAllLines(output, lines);
        foreach (string l in lines) TestContext.Progress.WriteLine(l);
    }

    [Test]
    public void TheCorridorFromTheForestSauvageBorderToCaerErasleighInPennine()
    {
        string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
        string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
        Assume.That(root != null && output != null);
        string previous = Environment.CurrentDirectory;
        var lines = new List<string>();
        var loaded = new List<Zone>();
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(LocalPathfindingMgr).Assembly,
                (name, asm, search) => name == "lib/Detour" ? NativeLibrary.Load(Path.Combine(root, "lib", "Detour.dll")) : IntPtr.Zero);
            Environment.CurrentDirectory = root;
            using var db = new SQLiteConnection($"Data Source={Path.GetFullPath("../data/opendaoc.sqlite3.db")};Read Only=True;Pooling=False;");
            db.Open();
            var nav = PathfindingProvider.LocalPathfindingMgr;
            Region region = (Region)typeof(UT_AuditedDungeonInstalledMesh)
                .GetMethod("BuildRegion", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { db, 1, loaded });
            Zone z14 = region.GetZone(620000, 370000);
            lines.Add($"zone {z14?.ID} {z14?.Description}");
            var goals = new[] { new Vector3(620918, 370752, 6137), new Vector3(621670, 370688, 6137), new Vector3(621195, 370300, 6137) };
            var starts = new List<(string Label, Vector3 Point)>
            {
                ("bots seen in zone 14 at the border", new Vector3(614112, 417733, 4486)),
                ("bots seen higher up", new Vector3(611942, 409072, 6205)),
                ("bots seen higher up 2", new Vector3(612128, 413188, 4389)),
            };
            for (int x = 596000; x <= 616000; x += 2000)
                starts.Add(($"border crossing x={x}", new Vector3(x, 417744, 4500)));
            foreach (var (label, point) in starts)
            {
                Vector3? floor = nav.GetClosestPoint(z14, point, 96, 96, 4096, nav.DefaultFilters);
                if (!floor.HasValue) { lines.Add($"{label}: no floor near {point:0}"); continue; }
                var results = new List<string>();
                foreach (var goal in goals)
                {
                    Vector3? goalFloor = nav.GetClosestPoint(z14, goal, 96, 96, 4096, nav.DefaultFilters);
                    if (!goalFloor.HasValue) { results.Add("goal has no floor"); continue; }
                    bool direct = AutonomousZoneItinerary.HasDirectCorridor(nav, z14, floor.Value, goalFloor.Value);
                    bool withRoads = AutonomousZoneItinerary.HasCompleteCorridor(nav, z14, floor.Value, goalFloor.Value, true);
                    results.Add($"goal {goalFloor.Value:0}: direct {direct}, with roads {withRoads}");
                }
                lines.Add($"{label}: floor {floor.Value:0}; " + string.Join(" | ", results));
            }
            {
                // Is the border usable at all? From the crossing the bots used, to a grid of floors across the whole zone 14.
                Vector3? from = nav.GetClosestPoint(z14, new Vector3(614000, 417744, 4440), 96, 96, 4096, nav.DefaultFilters);
                int tried = 0, reached = 0;
                var reachedAt = new List<string>();
                for (int x = 570000; x < 630000; x += 6000)
                for (int y = 356000; y < 417000; y += 6000)
                {
                    Vector3? g = nav.GetClosestPoint(z14, new Vector3(x, y, 4500), 96, 96, 9000, nav.DefaultFilters);
                    if (!g.HasValue || !from.HasValue) continue;
                    tried++;
                    if (AutonomousZoneItinerary.HasCompleteCorridor(nav, z14, from.Value, g.Value, true)) { reached++; if (reachedAt.Count < 12) reachedAt.Add($"{g.Value.X:0},{g.Value.Y:0},{g.Value.Z:0}"); }
                }
                lines.Add($"grid of floors in zone 14 reached from the crossing at 614000: {reached} of {tried}; first: {string.Join(" ", reachedAt)}");
            }
            {
                // Who reaches the muster posts? Every floor of a grid in zone 14 to the keep's post, by band of Y.
                Vector3? post = nav.GetClosestPoint(z14, new Vector3(620918, 370752, 6137), 96, 96, 4096, nav.DefaultFilters);
                var byBand = new SortedDictionary<int, (int Tried, int Reached)>();
                for (int x = 570000; x < 630000; x += 6000)
                for (int y = 356000; y < 417000; y += 6000)
                {
                    Vector3? g = nav.GetClosestPoint(z14, new Vector3(x, y, 4500), 96, 96, 9000, nav.DefaultFilters);
                    if (!g.HasValue || !post.HasValue) continue;
                    int band = y / 12000 * 12000;
                    byBand.TryGetValue(band, out var entry);
                    bool ok = AutonomousZoneItinerary.HasCompleteCorridor(nav, z14, g.Value, post.Value, true);
                    byBand[band] = (entry.Tried + 1, entry.Reached + (ok ? 1 : 0));
                }
                lines.Add($"post {post:0}: " + string.Join("; ", byBand.Select(b => $"y {b.Key}-{b.Key + 12000}: {b.Value.Reached}/{b.Value.Tried}")));
            }
            {
                // Caer Erasleigh itself (keep 52 at 621137,370619,6136): which rings of floor around it reach its centre and its post.
                var keep = new Vector3(621137, 370619, 6136);
                Vector3? centre = nav.GetClosestPoint(z14, keep, 160, 160, 800, nav.DefaultFilters);
                Vector3? postFloor = nav.GetClosestPoint(z14, new Vector3(620918, 370752, 6137), 96, 96, 4096, nav.DefaultFilters);
                lines.Add($"keep centre floor {centre?.ToString("0")}, post floor {postFloor?.ToString("0")}; centre to post {(centre.HasValue && postFloor.HasValue ? AutonomousZoneItinerary.HasDirectCorridor(nav, z14, centre.Value, postFloor.Value) : false)}, post to centre {(centre.HasValue && postFloor.HasValue ? AutonomousZoneItinerary.HasDirectCorridor(nav, z14, postFloor.Value, centre.Value) : false)}");
                foreach (int radius in new[] { 300, 600, 900, 1200, 1800, 2500, 3500, 5000, 8000 })
                {
                    int found = 0, toCentre = 0, fromCentre = 0;
                    for (int deg = 0; deg < 360; deg += 15)
                    {
                        double r = deg * Math.PI / 180;
                        Vector3? f = nav.GetClosestPoint(z14, new Vector3(keep.X + (float)Math.Cos(r) * radius, keep.Y + (float)Math.Sin(r) * radius, keep.Z), 96, 96, 1500, nav.DefaultFilters);
                        if (!f.HasValue || !centre.HasValue) continue;
                        found++;
                        if (AutonomousZoneItinerary.HasDirectCorridor(nav, z14, f.Value, centre.Value)) toCentre++;
                        if (AutonomousZoneItinerary.HasDirectCorridor(nav, z14, centre.Value, f.Value)) fromCentre++;
                    }
                    lines.Add($"   ring {radius}: floors {found}/24, reach the keep centre {toCentre}, reached from the centre {fromCentre}");
                }
            }
            {
                // How far from the keep does the corridor check still reach its centre? Points on the line from the border crossing to the keep.
                var keep = new Vector3(621137, 370619, 6136);
                Vector3? centre = nav.GetClosestPoint(z14, keep, 160, 160, 800, nav.DefaultFilters);
                Vector3 crossing = new(614000, 417744, 4440);
                float total = Vector3.Distance(new Vector3(crossing.X, crossing.Y, 0), new Vector3(keep.X, keep.Y, 0));
                lines.Add($"line from the border crossing to the keep: {total:0} units");
                for (float away = 3000; away < total + 1; away += 3000)
                {
                    float t = Math.Min(1f, away / total);
                    var p = new Vector3(keep.X + (crossing.X - keep.X) * t, keep.Y + (crossing.Y - keep.Y) * t, keep.Z + (crossing.Z - keep.Z) * t);
                    Vector3? f = nav.GetClosestPoint(z14, p, 200, 200, 1500, nav.DefaultFilters);
                    if (!f.HasValue || !centre.HasValue) { lines.Add($"   {away:0} away: no floor"); continue; }
                    bool direct = AutonomousZoneItinerary.HasDirectCorridor(nav, z14, f.Value, centre.Value);
                    bool roads = AutonomousZoneItinerary.HasCompleteCorridor(nav, z14, f.Value, centre.Value, true);
                    lines.Add($"   {away:0} away at {f.Value:0}: direct {direct}, with roads {roads}");
                }
            }
            {
                // Is the check transitive? crossing -> point 2600 north -> keep centre, against crossing -> keep centre.
                var keep = new Vector3(621137, 370619, 6136);
                Vector3? centre = nav.GetClosestPoint(z14, keep, 160, 160, 800, nav.DefaultFilters);
                Vector3? crossing = nav.GetClosestPoint(z14, new Vector3(614000, 417744, 4440), 96, 96, 1500, nav.DefaultFilters);
                Vector3? mid = nav.GetClosestPoint(z14, new Vector3(614399, 415112, 4854), 96, 96, 1500, nav.DefaultFilters);
                Vector3? mid2 = nav.GetClosestPoint(z14, new Vector3(616196, 403247, 5862), 96, 96, 1500, nav.DefaultFilters);
                bool D(Vector3? a, Vector3? b) => a.HasValue && b.HasValue && AutonomousZoneItinerary.HasDirectCorridor(nav, z14, a.Value, b.Value);
                float L(Vector3? a, Vector3? b) => a.HasValue && b.HasValue ? AutonomousZoneItinerary.CorridorLength(nav, z14, a.Value, b.Value) : float.NaN;
                lines.Add($"crossing {crossing?.ToString("0")}, mid {mid?.ToString("0")}, mid2 {mid2?.ToString("0")}, centre {centre?.ToString("0")}");
                lines.Add($"crossing->mid {D(crossing, mid)} ({L(crossing, mid):0}), mid->centre {D(mid, centre)} ({L(mid, centre):0}), crossing->mid2 {D(crossing, mid2)} ({L(crossing, mid2):0}), mid2->centre {D(mid2, centre)} ({L(mid2, centre):0}), crossing->centre {D(crossing, centre)} ({L(crossing, centre):0}), centre->crossing {D(centre, crossing)}");
            }
            {
                // From the crossing to the floors around the keep, ring by ring, and to the muster goals.
                var keep = new Vector3(621137, 370619, 6136);
                Vector3? crossing = nav.GetClosestPoint(z14, new Vector3(614000, 417744, 4440), 96, 96, 1500, nav.DefaultFilters);
                foreach (int radius in new[] { 0, 150, 300, 450, 700, 1000, 1500 })
                {
                    int found = 0, ok = 0;
                    for (int deg = 0; deg < 360; deg += (radius == 0 ? 360 : 15))
                    {
                        double r = deg * Math.PI / 180;
                        Vector3? f = nav.GetClosestPoint(z14, new Vector3(keep.X + (float)Math.Cos(r) * radius, keep.Y + (float)Math.Sin(r) * radius, keep.Z), 96, 96, 400, nav.DefaultFilters);
                        if (!f.HasValue || !crossing.HasValue) continue;
                        found++;
                        if (AutonomousZoneItinerary.HasDirectCorridor(nav, z14, crossing.Value, f.Value)) ok++;
                    }
                    lines.Add($"   from the crossing to the floors at radius {radius} around the keep: {ok}/{found}");
                }
                foreach (var goal in new[] { new Vector3(620918, 370752, 6137), new Vector3(621465, 370787, 6137), new Vector3(621670, 370688, 6137), new Vector3(621195, 370300, 6137) })
                {
                    Vector3? g = nav.GetClosestPoint(z14, goal, 96, 96, 400, nav.DefaultFilters);
                    lines.Add($"   crossing -> goal {goal:0}: floor {g?.ToString("0")} {(g.HasValue && crossing.HasValue ? AutonomousZoneItinerary.HasDirectCorridor(nav, z14, crossing.Value, g.Value) : false)}; ringed distance to keep {Vector2.Distance(new Vector2(goal.X, goal.Y), new Vector2(keep.X, keep.Y)):0}");
                }
            }
            {
                // Plain Detour, as far as it goes: follow the partial paths up to 120 times, no other rule. And the path's last node.
                var keep = new Vector3(621137, 370619, 6136);
                var nodes = new WrappedPathfindingNode[512];
                (bool Ok, Vector3 Last, int Hops) Walk(Vector3 a, Vector3 b)
                {
                    Vector3 last = a;
                    for (int hop = 0; hop < 120; hop++)
                    {
                        var res = nav.GetPathStraight(z14, a, b, nav.DefaultFilters, nodes);
                        if (res.NodeCount < 1) return (false, last, hop);
                        last = nodes[res.NodeCount - 1].Position;
                        if (Vector3.Distance(last, b) <= 48) return (true, last, hop);
                        if (res.Status != PathfindingStatus.PartialPathFound || Vector3.Distance(last, a) < 1) return (false, last, hop);
                        a = last;
                    }
                    return (false, last, 120);
                }
                Vector3? crossing = nav.GetClosestPoint(z14, new Vector3(614000, 417744, 4440), 96, 96, 1500, nav.DefaultFilters);
                Vector3? centre = nav.GetClosestPoint(z14, keep, 160, 160, 800, nav.DefaultFilters);
                foreach (var goal in new[] { new Vector3(620918, 370752, 6137), new Vector3(621465, 370787, 6137), new Vector3(621670, 370688, 6137), new Vector3(621195, 370300, 6137) })
                {
                    Vector3? g = nav.GetClosestPoint(z14, goal, 96, 96, 400, nav.DefaultFilters);
                    if (!g.HasValue || !crossing.HasValue || !centre.HasValue) continue;
                    var viaPlain = Walk(crossing.Value, g.Value);
                    var toCentre = Walk(crossing.Value, centre.Value);
                    var centreToGoal = Walk(centre.Value, g.Value);
                    {
                        Vector3? along = nav.GetMoveAlongSurface(z14, viaPlain.Last, g.Value, nav.DefaultFilters);
                        lines.Add($"   move along the surface from the path's end {viaPlain.Last:0} toward {g.Value:0}: {(along.HasValue ? along.Value.ToString("0") : "null")}; flat distance left {(along.HasValue ? Vector2.Distance(new Vector2(along.Value.X, along.Value.Y), new Vector2(g.Value.X, g.Value.Y)) : -1):0}");
                    }
                    lines.Add($"   plain Detour crossing -> goal {g.Value:0}: {viaPlain.Ok} in {viaPlain.Hops} hops, ends at {viaPlain.Last:0} ({Vector3.Distance(viaPlain.Last, g.Value):0} from it); crossing -> centre {toCentre.Ok} in {toCentre.Hops} hops, ends {toCentre.Last:0}; centre -> goal {centreToGoal.Ok}");
                }
            }
        }
        finally
        {
            foreach (var z in loaded) LocalPathfindingMgr.UnloadNavMesh(z);
            Environment.CurrentDirectory = previous;
        }
        File.WriteAllLines(output, lines);
        foreach (string l in lines) TestContext.Progress.WriteLine(l);
    }

    [Test]
    public void TheMusterPostsOfCaerErasleighJudgedFromEveryBorder()
    {
        string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
        string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
        Assume.That(root != null && output != null);
        string previous = Environment.CurrentDirectory;
        var lines = new List<string>();
        var loaded = new List<Zone>();
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(LocalPathfindingMgr).Assembly,
                (name, asm, search) => name == "lib/Detour" ? NativeLibrary.Load(Path.Combine(root, "lib", "Detour.dll")) : IntPtr.Zero);
            Environment.CurrentDirectory = root;
            using var db = new SQLiteConnection($"Data Source={Path.GetFullPath("../data/opendaoc.sqlite3.db")};Read Only=True;Pooling=False;");
            db.Open();
            var nav = PathfindingProvider.LocalPathfindingMgr;
            Region region = (Region)typeof(UT_AuditedDungeonInstalledMesh)
                .GetMethod("BuildRegion", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { db, 1, loaded });
            Zone z14 = region.GetZone(620000, 370000);
            var keep = new Vector3(621137, 370619, 6136);
            Vector3[] borders = AutonomousReachablePost.BorderPoints(nav, region, z14, eRealm.Albion);
            lines.Add($"border points of zone {z14.ID} for Albion: {borders.Length}");
            foreach (Vector3 b in borders)
            {
                int ok = 0;
                lines.Add($"   {b:0}");
            }
            for (int slot = 0; slot < 24; slot++)
            {
                double angle = slot * 2.39996323;
                float radius = 450 + 120 * MathF.Sqrt(slot);
                var raw = keep + new Vector3((float)Math.Cos(angle) * radius, (float)Math.Sin(angle) * radius, 0);
                Vector3? floor = nav.GetClosestPoint(z14, raw, 160, 160, 800, nav.DefaultFilters);
                Vector3 wanted = floor ?? keep;
                int atBorders = borders.Count(b => AutonomousZoneItinerary.HasDirectCorridor(nav, z14, b, wanted));
                Vector3 resolved = AutonomousReachablePost.Resolve(nav, z14, keep, wanted);
                Vector3 chosen = AutonomousReachablePost.ResolveFromBorders(nav, region, z14, eRealm.Albion, keep, wanted);
                int chosenFrom = borders.Count(b => AutonomousZoneItinerary.HasDirectCorridor(nav, z14, b, chosen));
                lines.Add($"slot {slot}: wanted {wanted:0} reached from {atBorders}/{borders.Length}; from the keep {resolved:0}; chosen {chosen:0} reached from {chosenFrom}/{borders.Length}");
            }
        }
        finally
        {
            foreach (var z in loaded) LocalPathfindingMgr.UnloadNavMesh(z);
            Environment.CurrentDirectory = previous;
        }
        File.WriteAllLines(output, lines);
        foreach (string l in lines) TestContext.Progress.WriteLine(l);
    }
}
