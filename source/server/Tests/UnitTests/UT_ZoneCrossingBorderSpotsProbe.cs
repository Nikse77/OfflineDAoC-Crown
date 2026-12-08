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
/// Owner 2026-12-08 (generic zone crossing): read-only probe of the installed navmesh and seams.json. For the border spots of the
/// relic raid's march (Cruachan Gorge 211 / Breifine 212 at x 385024) and the Emain Macha 214 / Breifine 212 border at y 352256,
/// which crossing AutonomousZoneItinerary.TryNextStep gives and whether its inside point is reachable from the bot's spot.
/// </summary>
[Explicit("Read-only installed navmesh probe: zone crossings (2026-12-08)"), NonParallelizable]
public class UT_ZoneCrossingBorderSpotsProbe
{
    [Test]
    public void CrossingsAtTodaysBorders()
    {
        string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
        Assert.That(root, Is.Not.Null.And.Not.Empty, "Set OFFLINE_DAOC_NAV_ROOT to an install's runtime/server folder");
        string previous = Environment.CurrentDirectory;
        var loaded = new List<Zone>();
        IntPtr detour = NativeLibrary.Load(Path.Combine(root, "lib", "Detour.dll"));
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(LocalPathfindingMgr).Assembly,
                (name, asm, search) => name == "lib/Detour" ? detour : IntPtr.Zero);
            Environment.CurrentDirectory = root;
            using var db = new SQLiteConnection($"Data Source={Path.GetFullPath("../data/opendaoc.sqlite3.db")};Read Only=True;Pooling=False;");
            db.Open();
            var nav = PathfindingProvider.LocalPathfindingMgr;
            Region region = (Region)typeof(UT_AuditedDungeonInstalledMesh)
                .GetMethod("BuildRegion", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { db, 200, loaded });
            TestContext.WriteLine($"seams.json covers region 200: {AutonomousZoneSeams.Covers(200)}");
            var nodes = new WrappedPathfindingNode[4096];
            void Probe(string label, Vector3 from, Vector3 to)
            {
                Zone a = region.GetZone((int)from.X, (int)from.Y), b = region.GetZone((int)to.X, (int)to.Y);
                Vector3 start = nav.GetClosestPoint(a, from, 256, 256, 2048, nav.DefaultFilters) ?? from;
                Vector3 goal = nav.GetClosestPoint(b, to, 256, 256, 2048, nav.DefaultFilters) ?? to;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                bool found = AutonomousZoneItinerary.TryNextStep(region, a, b, start, goal, nav, out var step);
                watch.Stop();
                string reach = "-";
                if (found)
                {
                    var path = nav.GetPathStraight(a, start, step.Inside, nav.DefaultFilters, nodes);
                    int n = Math.Min(path.NodeCount, nodes.Length);
                    float gap = n > 0 ? Vector3.Distance(nodes[n - 1].Position, step.Inside) : -1;
                    reach = $"{path.Status} nodes={n} gapToInside={gap:0}";
                }
                TestContext.WriteLine($"{label}: zones {a.ID}->{b.ID} found={found} ms={watch.ElapsedMilliseconds} " +
                    (found ? $"inside={step.Inside.X:0},{step.Inside.Y:0},{step.Inside.Z:0} outside={step.Outside.X:0},{step.Outside.Y:0},{step.Outside.Z:0} " +
                             $"fromStart={Vector3.Distance(start, step.Inside):0} stepLength={Vector3.Distance(step.Inside, step.Outside):0} walk={reach}" : ""));
            }
            // 16:14 group leaders on the 211 side, their slots on the 212 side
            Probe("Ranoorred 211->212", new(384960, 365037, 3500), new(387461, 364999, 3500));
            Probe("Bereralfrey 211->212", new(384852, 365130, 3500), new(387354, 365007, 3500));
            Probe("Wiloenbert back 212->211", new(387177, 364962, 3500), new(382574, 369754, 3500));
            // Emain Macha / Breifine border by the slope of 430.8k
            Probe("Emain 214->Breifine 212", new(430390, 352147, 3277), new(430300, 353200, 3300));
            Probe("Breifine 212->Emain 214", new(430300, 353200, 3300), new(430816, 351536, 2931));
        }
        finally
        {
            foreach (var z in loaded) LocalPathfindingMgr.UnloadNavMesh(z);
            Environment.CurrentDirectory = previous;
        }
    }
}
