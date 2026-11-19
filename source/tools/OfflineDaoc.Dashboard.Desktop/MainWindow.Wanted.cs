namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>The WANTED tab (owner 2026-11-19): the ten level 50 players and gamebots worth most bounty points, players who are offline included.</summary>
public partial class MainWindow
{
    private void ShowWanted(IReadOnlyList<WantedRow>? wanted, IReadOnlyList<StreakRecordRow>? records)
    {
        if (WantedGrid == null) return;
        SetGridItems(StreakRecordGrid, (records ?? []).ToList());
        StreakRecordSummary.Text = records == null || records.Count == 0
            ? "STREAK RECORDS  ·  nobody has reached a streak of 2 deathblows yet"
            : $"STREAK RECORDS  ·  THE {records.Count} LONGEST EVER, PLAYERS AND BOTS";
        SetGridItems(WantedGrid, (wanted ?? []).ToList());
        WantedSummary.Text = wanted == null || wanted.Count == 0
            ? "MOST WANTED  ·  nobody is on a streak of 2 deathblows or more"
            : $"MOST WANTED  ·  TOP {wanted.Count}, PLAYERS AND BOTS  ·  as last saved";
    }
}
