namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>The WANTED tab (owner 2026-11-19): the ten level 50 players and gamebots worth most bounty points, players who are offline included.</summary>
public partial class MainWindow
{
    private IReadOnlyList<WantedRow>? _wantedRows;
    private IReadOnlyList<StreakRecordRow>? _recordRows;
    private IReadOnlyList<LeaderRow>? _leaderRows;

    /// <summary>Owner 2026-11-20: one realm filter for the three lists of the tab; each realm has its own top (the snapshot carries them).</summary>
    private void SetUpWantedFilter()
    {
        WantedRealmFilter.ItemsSource = new[] { "All realms", "Albion", "Midgard", "Hibernia" };
        WantedRealmFilter.SelectedIndex = 0;
        WantedRealmFilter.SelectionChanged += (_, _) =>
        {
            RenderWanted();
            RenderLeaders();
        };
    }

    /// <summary>The realm chosen in the filter, or null for all realms.</summary>
    private string? WantedRealm => WantedRealmFilter.SelectedIndex > 0 ? WantedRealmFilter.SelectedItem?.ToString() : null;

    private static string RealmWords(string? realm) => realm == null ? string.Empty : $"{realm.ToUpperInvariant()}  ·  ";

    /// <summary>The rows of the realm in the order of its own top, numbered by it; with no realm, the overall top.</summary>
    internal static List<WantedRow> WantedFor(IReadOnlyList<WantedRow>? rows, string? realm) => realm == null
        ? (rows ?? []).Where(row => row.Position > 0).ToList()
        : (rows ?? []).Where(row => row.RealmPosition > 0 && row.Realm == realm).OrderBy(row => row.RealmPosition)
            .Select(row => row with { Position = row.RealmPosition }).ToList();

    internal static List<StreakRecordRow> RecordsFor(IReadOnlyList<StreakRecordRow>? rows, string? realm) => realm == null
        ? (rows ?? []).Where(row => row.Position > 0).ToList()
        : (rows ?? []).Where(row => row.RealmPosition > 0 && row.Realm == realm).OrderBy(row => row.RealmPosition)
            .Select(row => row with { Position = row.RealmPosition }).ToList();

    internal static List<LeaderRow> LeadersFor(IReadOnlyList<LeaderRow>? rows, string? realm) => realm == null
        ? (rows ?? []).Where(row => row.Position > 0).ToList()
        : (rows ?? []).Where(row => row.RealmPosition > 0 && row.Realm == realm).OrderBy(row => row.RealmPosition)
            .Select(row => row with { Position = row.RealmPosition }).ToList();

    private void ShowWanted(IReadOnlyList<WantedRow>? wanted, IReadOnlyList<StreakRecordRow>? records)
    {
        _wantedRows = wanted;
        _recordRows = records;
        RenderWanted();
    }

    private void RenderWanted()
    {
        if (WantedGrid == null) return;
        string? realm = WantedRealm;
        List<StreakRecordRow> records = RecordsFor(_recordRows, realm);
        SetGridItems(StreakRecordGrid, records);
        StreakRecordSummary.Text = records.Count == 0
            ? $"STREAK RECORDS  ·  {RealmWords(realm)}nobody has reached a streak of 2 deathblows yet"
            : $"STREAK RECORDS  ·  {RealmWords(realm)}THE {records.Count} LONGEST EVER, PLAYERS AND BOTS";
        List<WantedRow> wanted = WantedFor(_wantedRows, realm);
        SetGridItems(WantedGrid, wanted);
        WantedSummary.Text = wanted.Count == 0
            ? $"MOST WANTED  ·  {RealmWords(realm)}nobody is on a streak of 2 deathblows or more"
            : $"MOST WANTED  ·  {RealmWords(realm)}TOP {wanted.Count}, PLAYERS AND BOTS  ·  as last saved";
    }
}
