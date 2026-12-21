using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// Owner 2026-12-21: before each server start the rotated server logs (<c>server</c>, <c>warn</c>, <c>error</c> and
/// <c>gm-action.YYYY-MM-DD.N.log</c>) dated before the day before yesterday are deleted. NLog's <c>maxArchiveDays</c> left
/// files 18 days old. The date in the name decides; the current <c>.log</c> files and every other file stay.
/// <c>tools\dev-workflow\start_server.ps1</c> applies the same rule.
/// </summary>
internal static class OldServerLogs
{
    /// <summary>Today, yesterday and the day before yesterday are kept.</summary>
    public const int DaysKept = 3;

    private static readonly Regex RotatedName = new(
        @"^(server|warn|error|gm-action)\.(\d{4}-\d{2}-\d{2})\.\d+\.log$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>True when <paramref name="fileName"/> is a rotated log dated before the first kept day.</summary>
    public static bool IsExpired(string fileName, DateTime today)
    {
        Match match = RotatedName.Match(fileName);
        if (!match.Success) return false;
        if (!DateTime.TryParseExact(match.Groups[2].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date))
            return false;
        return date < today.Date.AddDays(1 - DaysKept);
    }

    /// <summary>Deletes the expired rotated logs in <paramref name="directory"/>; a file that cannot be deleted is skipped.</summary>
    public static (int Files, long Bytes) Delete(string directory, DateTime today)
    {
        if (!Directory.Exists(directory)) return (0, 0);
        int files = 0;
        long bytes = 0;
        foreach (string path in Directory.EnumerateFiles(directory))
        {
            if (!IsExpired(Path.GetFileName(path), today)) continue;
            try
            {
                long length = new FileInfo(path).Length;
                File.Delete(path);
                files++;
                bytes += length;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return (files, bytes);
    }
}
