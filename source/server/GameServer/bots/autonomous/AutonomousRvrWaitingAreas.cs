using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-13: a gamebot with no party waits for one at its home keep, but spread inside the keep, not piled on the pad. The
/// owner marked four points of ground that is safe to stand on; each bot has a place of its own inside them (the same place every
/// time, from its id), on floor the navmesh accepts and that joins the keep. Only the three home keeps (Svasud Faste, Castle Sauvage, Druim Ligen) have their area so far.
/// </summary>
public static class AutonomousRvrWaitingAreas
{
    /// <summary>Svasud Faste (Midgard), in Uppland: the owner's four points 44892,62643 / 44398,63554 / 45964,64035 / 46271,63246 of the
    /// zone (offset 720896,606208), taken in the order he gave them, which goes round the area.</summary>
    private static readonly Vector2[] SvasudFaste =
    [
        new(720896 + 44892, 606208 + 62643),
        new(720896 + 44398, 606208 + 63554),
        new(720896 + 45964, 606208 + 64035),
        new(720896 + 46271, 606208 + 63246),
    ];

    private const float SvasudFasteZ = 5736;

    /// <summary>Castle Sauvage (Albion), in Forest Sauvage of region 1: the owner's four points 20182,59834 / 20220,59162 / 18771,59043 /
    /// 18748,59788 of the zone (offset 565248,417792), in the order he gave them, which goes round the area.</summary>
    private static readonly Vector2[] CastleSauvage =
    [
        new(565248 + 20182, 417792 + 59834),
        new(565248 + 20220, 417792 + 59162),
        new(565248 + 18771, 417792 + 59043),
        new(565248 + 18748, 417792 + 59788),
    ];

    private const float CastleSauvageZ = 2600;

    /// <summary>Druim Ligen (Hibernia), in Connacht of region 200: the owner's four points 47479,1689 / 48336,2605 / 47600,2948 / 47136,2477
    /// of the zone (offset 286720,417792), in the order he gave them, which goes round the area.</summary>
    private static readonly Vector2[] DruimLigen =
    [
        new(286720 + 47479, 417792 + 1689),
        new(286720 + 48336, 417792 + 2605),
        new(286720 + 47600, 417792 + 2948),
        new(286720 + 47136, 417792 + 2477),
    ];

    private const float DruimLigenZ = 5184;

    /// <summary>How near the edges a place may be (a fraction of the area): the bots stand inside, not on the line.</summary>
    private const double EdgeMargin = 0.08;

    /// <summary>The area of a keep, by its name.</summary>
    public static bool TryGet(string keepName, out Vector2[] corners, out float z)
    {
        switch (keepName)
        {
            case "Svasud Faste":
                corners = SvasudFaste;
                z = SvasudFasteZ;
                return true;
            case "Castle Sauvage":
                corners = CastleSauvage;
                z = CastleSauvageZ;
                return true;
            case "Druim Ligen":
                corners = DruimLigen;
                z = DruimLigenZ;
                return true;
            default:
                corners = null;
                z = 0;
                return false;
        }
    }

    /// <summary>The point of the four-cornered area at (u, v), both 0 to 1 (corners taken round the area). Pure.</summary>
    public static Vector2 PointAt(IReadOnlyList<Vector2> corners, double u, double v) =>
        (float)((1 - u) * (1 - v)) * corners[0] + (float)(u * (1 - v)) * corners[1] +
        (float)(u * v) * corners[2] + (float)((1 - u) * v) * corners[3];

    /// <summary>True when <paramref name="point"/> is inside the (convex) area. Pure.</summary>
    public static bool Inside(IReadOnlyList<Vector2> corners, Vector2 point)
    {
        int sign = 0;
        for (int i = 0; i < corners.Count; i++)
        {
            Vector2 edge = corners[(i + 1) % corners.Count] - corners[i];
            Vector2 toPoint = point - corners[i];
            float cross = edge.X * toPoint.Y - edge.Y * toPoint.X;
            if (cross == 0)
                continue;
            int side = cross > 0 ? 1 : -1;
            if (sign == 0)
                sign = side;
            else if (side != sign)
                return false;
        }
        return true;
    }

    /// <summary>
    /// The places to try for a bot, the first being the one it should have: the same list every time for the same bot, spread over
    /// the area, never on its edge. Pure.
    /// </summary>
    public static IEnumerable<Vector2> Candidates(IReadOnlyList<Vector2> corners, long botId, int attempts = 8)
    {
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            // A well mixed hash (splitmix64): the cheap multiplicative one of the gate fan put the places of consecutive ids on lines.
            ulong z = unchecked((ulong)botId * 0x9E3779B97F4A7C15UL + (ulong)attempt * 0xD1B54A32D192ED03UL);
            z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
            z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
            z ^= z >> 31;
            double u = EdgeMargin + (z >> 32) / 4294967296.0 * (1 - 2 * EdgeMargin);
            double v = EdgeMargin + (z & 0xFFFFFFFF) / 4294967296.0 * (1 - 2 * EdgeMargin);
            yield return PointAt(corners, u, v);
        }
    }

    /// <summary>
    /// Owner 2026-11-14: the bots waiting in the area all stood facing the same way (the way they had walked in). Each one is turned to
    /// a direction of its own, 0 to 4095 as the client reads a heading: the same one every time for the same bot, not tied to its place
    /// (another salt of the same hash). Pure.
    /// </summary>
    public static ushort Facing(long botId)
    {
        ulong z = unchecked((ulong)botId * 0x9E3779B97F4A7C15UL + 0x632BE59BD9B4E019UL);
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        z ^= z >> 31;
        return (ushort)(z % 4096);
    }

    /// <summary>
    /// The bot's place: the first candidate that has floor within sixty units, still inside the area and, when a check is given, joined
    /// to the keep. False when none fits (the caller then uses the usual staging point).
    /// </summary>
    public static bool TryChoosePoint(IPathfindingMgr nav, Zone zone, IReadOnlyList<Vector2> corners, float z, long botId,
        Func<Vector3, bool> joinsKeep, out Vector3 point)
    {
        point = default;
        if (zone == null || nav == null || !nav.IsAvailable || !nav.HasNavmesh(zone))
            return false;
        foreach (Vector2 candidate in Candidates(corners, botId))
        {
            Vector3? floor = nav.GetClosestPoint(zone, new Vector3(candidate.X, candidate.Y, z), 48, 48, 96, nav.DefaultFilters);
            if (!floor.HasValue ||
                Vector2.Distance(new Vector2(floor.Value.X, floor.Value.Y), candidate) > 60 ||
                !Inside(corners, new Vector2(floor.Value.X, floor.Value.Y)) ||
                (joinsKeep != null && !joinsKeep(floor.Value)))
                continue;
            point = floor.Value;
            return true;
        }
        return false;
    }
}
