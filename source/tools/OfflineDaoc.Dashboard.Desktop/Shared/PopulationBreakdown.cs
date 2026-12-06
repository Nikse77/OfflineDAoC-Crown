using System;
using System.Collections.Generic;
using System.Linq;

namespace OfflineDaoc.Launcher;

/// <summary>The fields the population summary needs from one roster bot.</summary>
internal readonly record struct PopulationBot(int Level, string ObjectiveKind, bool IsOnline, bool IsParked, bool DeletionQueued);

/// <summary>One band of the Active Population summary. Parked bots are a state of their own; offline bots are not counted in a goal.</summary>
internal sealed record PopulationBreakdownRow(string Band, int SoloPve, int GroupPve, int RvR, int Battleground,
    int Parked, int Offline, int Other, bool IsTotal = false)
{
    public int Total => SoloPve + GroupPve + RvR + Battleground + Parked + Offline + Other;
}

/// <summary>
/// The Active Population summary: every band of the Bot Goals levels, with the online bots split by
/// their active goal. Parked bots are counted separately even when they are offline; offline bots
/// without parking go to Offline; an online bot with no known goal goes to Other.
/// </summary>
internal static class PopulationBreakdown
{
    internal static readonly string[] Bands =
    {
        "1–14", "15–19", "20–24", "25–29", "30–35", "36–49", "50",
    };

    internal static IReadOnlyList<PopulationBreakdownRow> Build(IEnumerable<PopulationBot> bots)
    {
        Dictionary<string, Counts> counts = Bands.ToDictionary(band => band, _ => new Counts(), StringComparer.Ordinal);

        foreach (PopulationBot bot in bots)
        {
            if (bot.DeletionQueued)
                continue;

            counts[BandOf(bot.Level)].Add(CategoryOf(bot));
        }

        List<PopulationBreakdownRow> rows = Bands.Select(band => counts[band].ToRow(band)).ToList();
        rows.Add(new PopulationBreakdownRow("TOTAL",
            rows.Sum(row => row.SoloPve),
            rows.Sum(row => row.GroupPve),
            rows.Sum(row => row.RvR),
            rows.Sum(row => row.Battleground),
            rows.Sum(row => row.Parked),
            rows.Sum(row => row.Offline),
            rows.Sum(row => row.Other),
            IsTotal: true));
        return rows;
    }

    internal static string BandOf(int level) => level switch
    {
        <= 14 => "1–14",
        <= 19 => "15–19",
        <= 24 => "20–24",
        <= 29 => "25–29",
        <= 35 => "30–35",
        <= 49 => "36–49",
        _ => "50",
    };

    private static Category CategoryOf(PopulationBot bot)
    {
        if (bot.IsParked)
            return Category.Parked;

        if (!bot.IsOnline)
            return Category.Offline;

        string kind = bot.ObjectiveKind ?? string.Empty;

        if (kind.Equals("SoloPve", StringComparison.OrdinalIgnoreCase))
            return Category.SoloPve;

        if (kind.Equals("GroupPve", StringComparison.OrdinalIgnoreCase))
            return Category.GroupPve;

        if (kind.Equals("RvR", StringComparison.OrdinalIgnoreCase))
            return Category.RvR;

        if (kind.Equals("Battleground", StringComparison.OrdinalIgnoreCase))
            return Category.Battleground;

        return Category.Other;
    }

    private enum Category
    {
        SoloPve,
        GroupPve,
        RvR,
        Battleground,
        Parked,
        Offline,
        Other,
    }

    private sealed class Counts
    {
        private int _soloPve;
        private int _groupPve;
        private int _rvr;
        private int _battleground;
        private int _parked;
        private int _offline;
        private int _other;

        public void Add(Category category)
        {
            switch (category)
            {
                case Category.SoloPve: _soloPve++; break;
                case Category.GroupPve: _groupPve++; break;
                case Category.RvR: _rvr++; break;
                case Category.Battleground: _battleground++; break;
                case Category.Parked: _parked++; break;
                case Category.Offline: _offline++; break;
                default: _other++; break;
            }
        }

        public PopulationBreakdownRow ToRow(string band) =>
            new(band, _soloPve, _groupPve, _rvr, _battleground, _parked, _offline, _other);
    }
}
