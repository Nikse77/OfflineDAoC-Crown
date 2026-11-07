using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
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
}
