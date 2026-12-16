using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-16: the fingerprint of the doors that affect a zone's navmesh. It uses the same blocking-door rule as
    /// LocalPathfindingMgr.UpdateDoorFlags, so doors that can be opened by interaction never change it. A memory on disk
    /// stores the fingerprint of its zone(s) and is valid only while the current fingerprint matches.
    /// </summary>
    public static class NavigationDoorFingerprint
    {
        private sealed class Cached
        {
            public long Revision;
            public string Fingerprint;
        }

        private static readonly ConditionalWeakTable<Zone, Cached> Cache = new();

        /// <summary>Pure: ordered SHA-256 of (DoorId, Blocking), sorted by (DoorId, Blocking).</summary>
        public static string Compute(IEnumerable<(int DoorId, bool Blocking)> doors)
        {
            var text = new StringBuilder();
            foreach (var door in (doors ?? Enumerable.Empty<(int, bool)>())
                         .OrderBy(door => door.DoorId).ThenBy(door => door.Blocking))
                text.Append(door.DoorId).Append(':').Append(door.Blocking ? '1' : '0').Append('\n');
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        }

        /// <summary>
        /// The current fingerprint of a zone's blocking doors. The result is cached per zone and recomputed only when
        /// <see cref="NavigationGeometryRevision"/> of the zone changes.
        /// </summary>
        public static string ForZone(Zone zone)
        {
            if (zone == null) return Compute(Array.Empty<(int, bool)>());
            Cached cached = Cache.GetOrCreateValue(zone);
            lock (cached)
            {
                long revision = NavigationGeometryRevision.Read(zone);
                if (cached.Fingerprint != null && cached.Revision == revision)
                    return cached.Fingerprint;
                string fingerprint = Compute(LocalPathfindingMgr.RegisteredDoorStates(zone));
                if (NavigationGeometryRevision.Read(zone) == revision)
                {
                    cached.Revision = revision;
                    cached.Fingerprint = fingerprint;
                }
                return fingerprint;
            }
        }

        /// <summary>True when a disk entry stored for this zone still matches the zone's current door states.</summary>
        public static bool Matches(Zone zone, string stored) =>
            zone != null && !string.IsNullOrEmpty(stored) &&
            string.Equals(ForZone(zone), stored, StringComparison.Ordinal);
    }
}
