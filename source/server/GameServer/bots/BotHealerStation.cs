using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-17: how a support healer (Cleric, Druid, Healer) of an autonomous group plays a fight. Heals come first; it casts
    /// offensive spells only with mana kept back for the heals; it stands where all the party is in heal reach (owner 2026-11-20: on a
    /// ring of 600 units, plus or minus 100, around the middle of the members who are closest to one another); a melee attacker is
    /// answered with the weapon, which goes away as soon as nobody hits it in melee. The rules are pure, the brain applies them
    /// (BotBrain.PerformGroupSupport).
    /// </summary>
    public static class BotHealerStation
    {
        /// <summary>The offensive spells wait until the mana is above this, so the heals always have it (owner's rule, value mine).</summary>
        public const int OffenseManaReserve = 75;

        /// <summary>Members within this of each other count as the same cluster (the party's core). Owner 2026-11-20: 2,000 (was 1,200).</summary>
        public const int ClusterRadius = 2_000;

        /// <summary>No member farther than this from the healer: under the heal reach (BotSupportReach.SupportRadius, 2,500) with a margin of 100.</summary>
        public const int MemberReach = 2_400;

        /// <summary>Owner 2026-11-20: the healer stands this far from the cluster's middle...</summary>
        public const int StationDistance = 600;

        /// <summary>...and is left where it stands within this of that distance (500 to 700 from the middle).</summary>
        public const int StationMargin = 100;

        /// <summary>Owner 2026-11-21: in a PvE zone (a PvE group's healers, a companion outside the 12 frontier zones) the healer stands this far from the middle...</summary>
        public const int StationDistancePve = 100;

        /// <summary>...and is left where it stands within this of that distance (50 to 150 from the middle).</summary>
        public const int StationMarginPve = 50;

        public static bool MayCastOffense(int manaPercent) => manaPercent > OffenseManaReserve;

        /// <summary>
        /// Owner 2026-11-28: a cure is not picked while a heal or cure is already being cast.
        /// A Healer with its instant heal ready kept restarting Cleanse Mind every think on a
        /// mezzed member (the mez-cure branch had no recast gate), so the three-second cast
        /// never finished and the member stayed mezzed.
        /// </summary>
        public static bool MayPickCure(bool isCastingHeal) => !isCastingHeal;

        /// <summary>A healer standing with a quiet party (nobody fights, it is not buffing, it does not walk) heals everyone below this.</summary>
        public const int TopUpBelowPercent = 99;

        /// <summary>
        /// The middle of the party's core: the cluster of members within <see cref="ClusterRadius"/> of one another that has the
        /// most members (the one nearest the healer when equal), and the center of the smallest circle that holds them all, which is as far
        /// from the farthest members as it can be (two members: their middle; three: the point equidistant from the three, or the middle of
        /// the two farthest when the third is inside). Null with no member.
        /// </summary>
        /// <param name="anchor">
        /// Owner 2026-11-20, for the companions of a player's group: the player. The core is then the members within
        /// <see cref="ClusterRadius"/> of it, the player included, whatever the biggest cluster is (a cluster of companions 2,700 units from the
        /// player kept the healers away from it for the whole fight).
        /// </param>
        public static Vector3? Station(IReadOnlyList<Vector3> members, Vector3 healer, Vector3? anchor = null)
        {
            if (members == null || members.Count == 0) return null;
            if (anchor.HasValue)
            {
                var around = new List<Vector3>();
                foreach (Vector3 member in members)
                    if (Vector3.Distance(anchor.Value, member) <= ClusterRadius) around.Add(member);
                if (around.Count > 0) return CenterOfSmallestCircle(around);
            }
            int best = -1, bestCount = 0;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < members.Count; i++)
            {
                int count = 0;
                foreach (Vector3 other in members)
                    if (Vector3.Distance(members[i], other) <= ClusterRadius) count++;
                float distance = Vector3.Distance(members[i], healer);
                if (count > bestCount || count == bestCount && distance < bestDistance)
                {
                    best = i;
                    bestCount = count;
                    bestDistance = distance;
                }
            }
            var cluster = new List<Vector3>();
            foreach (Vector3 member in members)
                if (Vector3.Distance(members[best], member) <= ClusterRadius)
                    cluster.Add(member);
            return CenterOfSmallestCircle(cluster);
        }

        /// <summary>The center of the smallest circle (on the ground plane) that holds every point; the height is the points' average.</summary>
        public static Vector3 CenterOfSmallestCircle(IReadOnlyList<Vector3> points)
        {
            float height = 0;
            foreach (Vector3 point in points) height += point.Z;
            height /= points.Count;
            Vector2 center = new(points[0].X, points[0].Y);
            float radius = 0;
            bool found = points.Count == 1;
            for (int i = 0; i < points.Count; i++)
                for (int j = i + 1; j < points.Count; j++)
                {
                    Vector2 a = new(points[i].X, points[i].Y), b = new(points[j].X, points[j].Y);
                    Consider((a + b) / 2, Vector2.Distance(a, b) / 2);
                    for (int k = j + 1; k < points.Count; k++)
                    {
                        Vector2 c = new(points[k].X, points[k].Y);
                        float d = 2 * (a.X * (b.Y - c.Y) + b.X * (c.Y - a.Y) + c.X * (a.Y - b.Y));
                        if (MathF.Abs(d) < 1e-3f) continue;
                        float a2 = a.LengthSquared(), b2 = b.LengthSquared(), c2 = c.LengthSquared();
                        Vector2 round = new((a2 * (b.Y - c.Y) + b2 * (c.Y - a.Y) + c2 * (a.Y - b.Y)) / d,
                            (a2 * (c.X - b.X) + b2 * (a.X - c.X) + c2 * (b.X - a.X)) / d);
                        Consider(round, Vector2.Distance(round, a));
                    }
                }
            return new Vector3(center, height);

            void Consider(Vector2 candidate, float candidateRadius)
            {
                if (found && candidateRadius >= radius) return;
                foreach (Vector3 point in points)
                    if (Vector2.Distance(candidate, new Vector2(point.X, point.Y)) > candidateRadius + 0.5f) return;
                center = candidate;
                radius = candidateRadius;
                found = true;
            }
        }

        /// <summary>The distance on the ground between two points (the height does not count: a healer on a slope is still on its ring).</summary>
        private static float Ground(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.X, a.Y), new Vector2(b.X, b.Y));

        /// <summary>
        /// Whether the healer has to walk: it is outside the ring (nearer than 500 or farther than 700 from the cluster's middle), or a
        /// member is out of its reach. Inside the ring with every member in reach it stays where it is, whatever the exact spot.
        /// </summary>
        public static bool MustMove(Vector3 healer, Vector3 middle, IReadOnlyList<Vector3> members, int stationDistance = StationDistance, int stationMargin = StationMargin)
        {
            float distance = Ground(healer, middle);
            if (distance < stationDistance - stationMargin || distance > stationDistance + stationMargin) return true;
            foreach (Vector3 member in members)
                if (Vector3.Distance(healer, member) > MemberReach) return true;
            return false;
        }

        /// <summary>A walk to the station ends as soon as the healer is inside the ring with every member in reach.</summary>
        public static bool Arrived(Vector3 healer, Vector3 middle, IReadOnlyList<Vector3> members, int stationDistance = StationDistance, int stationMargin = StationMargin) =>
            !MustMove(healer, middle, members, stationDistance, stationMargin);

        /// <summary>How many points of the ring are tried (one every 15 degrees).</summary>
        public const int RingPoints = 24;

        /// <summary>Points of the ring that are this much nearer to an enemy than the best one count as equally good: the nearest to the healer is taken.</summary>
        public const int SpotTolerance = 300;

        /// <summary>
        /// Where the healer walks to (owner 2026-11-20): the point of the ring (600 from the middle) farthest from the enemies, the distance
        /// to the nearest enemy being what counts; of the points about as far as the best one (<see cref="SpotTolerance"/>) the one nearest
        /// to the healer, so it does not cross more of the fight than it must. With no enemy known: the point of the ring on the side where
        /// the healer already stands; at the middle itself (no side), behind the group (<paramref name="behind"/>, a direction on the ground:
        /// opposite to where the group's leader and the healer itself face), and to the west when none is given.
        /// </summary>
        public static Vector3 Spot(Vector3 middle, Vector3 healer, IReadOnlyList<Vector3> enemies, Vector2? behind = null, int stationDistance = StationDistance)
        {
            if (enemies == null || enemies.Count == 0)
            {
                Vector2 side = new(healer.X - middle.X, healer.Y - middle.Y);
                if (side.Length() < 1f)
                    side = behind is { } back && back.Length() >= 1f ? back : new Vector2(-1f, 0f);
                side = Vector2.Normalize(side) * stationDistance;
                return new Vector3(middle.X + side.X, middle.Y + side.Y, middle.Z);
            }

            var points = new Vector3[RingPoints];
            var scores = new float[RingPoints];
            float best = float.MinValue;
            for (int index = 0; index < RingPoints; index++)
            {
                double angle = index * Math.PI * 2 / RingPoints;
                points[index] = new Vector3(middle.X + (float)(Math.Cos(angle) * stationDistance),
                    middle.Y + (float)(Math.Sin(angle) * stationDistance), middle.Z);
                float nearest = float.MaxValue;
                foreach (Vector3 enemy in enemies)
                    nearest = Math.Min(nearest, Ground(points[index], enemy));
                scores[index] = nearest;
                best = Math.Max(best, nearest);
            }

            int chosen = -1;
            float chosenDistance = float.MaxValue;
            for (int index = 0; index < RingPoints; index++)
            {
                if (scores[index] < best - SpotTolerance) continue;
                float distance = Ground(points[index], healer);
                if (distance < chosenDistance)
                {
                    chosen = index;
                    chosenDistance = distance;
                }
            }

            return points[chosen];
        }

        /// <summary>
        /// A healer hit in melee cannot finish a cast, so it heals only with an instant spell (BotBrain.CheckHeals already keeps to the
        /// instants while it is interrupted). When no instant heal went off this turn the weapon is out against the attacker; with nobody
        /// hitting it in melee the weapon is away.
        /// </summary>
        public static bool DrawsWeapon(bool hitInMelee, bool healedThisTurn) => hitInMelee && !healedThisTurn;
    }
}
