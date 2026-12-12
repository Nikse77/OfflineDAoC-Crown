using System.Windows;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>The "Active RvR" tab (roaming bots and warbands) and the "Frontiers" tab (relics, frontier keeps, battlegrounds, battleground keeps).</summary>
public partial class MainWindow
{
    private List<BotRow> _shownRvr = [];

    private void SetUpRvr()
    {
        RvrRealm.ItemsSource = new[] { "All realms", "Albion", "Midgard", "Hibernia" };
        RvrRealm.SelectedIndex = 0;
        RvrRealm.SelectionChanged += (_, _) => RenderActiveRvr();
        RvrSearch.TextChanged += (_, _) => RenderActiveRvr();
        ShowBattlegrounds(null, false);
        ShowRelics(null);
    }

    private void RenderActiveRvr()
    {
        if (RvrGrid == null) return;
        string realm = RvrRealm.SelectedItem?.ToString() ?? "All realms";
        string search = RvrSearch.Text.Trim();
        _shownRvr = _bots
            .Where(bot => bot.IsOnline && !bot.DeletionQueued && bot.ObjectiveKind.Equals("RvR", StringComparison.OrdinalIgnoreCase))
            .Where(bot => (realm == "All realms" || bot.Realm == realm) &&
                          (search.Length == 0 || $"{bot.Name} {bot.ClassName} {bot.ZoneName} {bot.Activity}".Contains(search, StringComparison.OrdinalIgnoreCase)))
            // The launcher's table opens sorted by name (its default sort replaces any other order).
            .OrderBy(bot => bot.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        SetGridItems(RvrGrid, _shownRvr);
        ShowRelics(_rvrWorld?.Objectives);
        RenderRealmEvents();
        EventsUpdated.Text = _rvrWorld == null
            ? "REALM EVENTS — awaiting the server's first snapshot"
            : $"REALM EVENTS  ·  {(_rvrServerRunning ? DateTime.UtcNow - _rvrWorld.UpdatedUtc > TimeSpan.FromMinutes(6) ? "Old snapshot" : "Snapshot" : "Server stopped — last known state")} {_rvrWorld.UpdatedUtc.ToLocalTime():g}  ·  Red: battle/drop  ·  Purple: relic carrier  ·  Gold: rally";
    }

    private void ShowKeeps(IReadOnlyList<KeepRow>? keeps)
    {
        if (KeepGrid == null || BattlegroundKeepGrid == null) return;
        // The frontier keeps and the battleground keeps are two lists (owner 2026-11-20); a frontier keep's location ends with "frontier".
        List<KeepRow> ordered = (keeps ?? [])
            .OrderBy(keep => keep.Location, StringComparer.OrdinalIgnoreCase).ThenBy(keep => keep.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        SetGridItems(KeepGrid, ordered.Where(IsFrontierKeep).ToList());
        SetGridItems(BattlegroundKeepGrid, ordered.Where(keep => !IsFrontierKeep(keep)).ToList());
    }

    private static bool IsFrontierKeep(KeepRow keep) => keep.Location.EndsWith(" frontier", StringComparison.OrdinalIgnoreCase);

    /// <summary>The six relics, first table of the Frontiers tab (owner 2026-12-12: moved out of Realm Events).</summary>
    private void ShowRelics(IReadOnlyList<RvrObjective>? objectives)
    {
        if (RelicGrid == null) return;
        List<RelicRow> rows = (objectives ?? [])
            .Where(objective => objective.Kind.Equals("Relic", StringComparison.OrdinalIgnoreCase))
            .OrderBy(objective => objective.Owner, StringComparer.OrdinalIgnoreCase)
            .ThenBy(objective => objective.Name, StringComparer.OrdinalIgnoreCase)
            .Select(objective => new RelicRow(objective.Name, objective.Owner, objective.State, objective.Location,
                objective.Carrier, objective.Forces))
            .ToList();
        SetGridItems(RelicGrid, rows);
    }

    private void ShowLeaders(IReadOnlyList<LeaderRow>? leaders)
    {
        _leaderRows = leaders;
        RenderLeaders();
    }

    private void RenderLeaders()
    {
        if (LeaderGrid == null) return;
        string? realm = WantedRealm;
        List<LeaderRow> leaders = LeadersFor(_leaderRows, realm);
        SetGridItems(LeaderGrid, leaders);
        LeaderSummary.Text = leaders.Count == 0
            ? $"MOST REALM POINTS  ·  {RealmWords(realm)}no bot has earned any yet"
            : $"MOST REALM POINTS  ·  {RealmWords(realm)}TOP {leaders.Count} BOTS  ·  as last saved";
    }

    private void ShowBattlegrounds(IReadOnlyList<BattlegroundStatus>? battlegrounds, bool serverRunning)
    {
        if (BattlegroundGrid == null) return;
        if (battlegrounds == null || battlegrounds.Count == 0)
        {
            BattlegroundGrid.ItemsSource = new List<BattlegroundRow>();
            BattlegroundSummary.Text = serverRunning
                ? "Waiting for the first battleground report from the server…"
                : "Server stopped — no battleground activity.";
            return;
        }

        var rows = battlegrounds.Select(bg => new BattlegroundRow(bg.Name, $"{bg.MinLevel}–{bg.MaxLevel}",
            string.IsNullOrEmpty(bg.CentralKeep) ? "(none)" : bg.CentralKeep, string.IsNullOrEmpty(bg.Owner) ? "—" : bg.Owner,
            bg.AlbionInside, bg.MidgardInside, bg.HiberniaInside, bg.AlbionInside + bg.MidgardInside + bg.HiberniaInside,
            $"{bg.AlbionTravelling} / {bg.MidgardTravelling} / {bg.HiberniaTravelling}")).ToList();
        SetGridItems(BattlegroundGrid, rows);
        int inside = rows.Sum(row => row.Total);
        int active = rows.Count(row => row.Total > 0);
        BattlegroundSummary.Text = serverRunning
            ? $"{inside} bots inside {active} of {rows.Count} battlegrounds"
            : "Server stopped — last known battleground state shown.";
    }
}
