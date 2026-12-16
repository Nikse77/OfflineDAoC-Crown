using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-16: the fixed navmesh files are shared by every memory saved beside them. The fingerprint of a navmesh
    /// folder covers only the base files (*.nav, seams.json, roads.json, pockets.json, border-field.json), so files written
    /// by the server (zonesteps.cache, muster-posts.json and future memories) never invalidate each other.
    /// </summary>
    public static class AutonomousNavmeshFingerprint
    {
        private static readonly HashSet<string> BaseJsonFiles = new(StringComparer.OrdinalIgnoreCase)
        {
            "seams.json",
            "roads.json",
            "pockets.json",
            "border-field.json",
        };

        /// <summary>Pure: true for a navmesh file that belongs to the fingerprint.</summary>
        public static bool IsBaseFile(string path)
        {
            string name = Path.GetFileName(path);
            return string.Equals(Path.GetExtension(name), ".nav", StringComparison.OrdinalIgnoreCase) ||
                BaseJsonFiles.Contains(name);
        }

        /// <summary>The fingerprint of the base navmesh files in a folder, or null when the folder is missing.</summary>
        public static string Compute(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return null;
            var parts = Directory.EnumerateFiles(directory)
                .Where(IsBaseFile)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .Select(path => { var info = new FileInfo(path); return $"{info.Name}:{info.Length}:{info.LastWriteTimeUtc.Ticks}"; });
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", parts))));
        }
    }
}
