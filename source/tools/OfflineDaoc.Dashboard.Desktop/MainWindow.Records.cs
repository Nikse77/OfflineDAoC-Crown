using System.Data.SQLite;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DOL.GS;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>The "Realm Records" tab: the event history ledger the server keeps apart from the game database.</summary>
public partial class MainWindow
{
    private const int RecordPageSize = 100;

    private readonly DispatcherTimer _recordDebounce = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private int _recordPage;
    private int _recordRequest;

    private void SetUpRecords()
    {
        RecordRealm.ItemsSource = new[] { "All realms", "Albion", "Midgard", "Hibernia" };
        // Owner 2026-12-11 (dragon raid plan, C8): "Raid" is the kind the raid core records for a raid on a boss (the dragon raid); C9: "Relic raid" for relic raids.
        RecordKind.ItemsSource = new[] { "All events", "Raid", "Relic raid", "Dragon", "Epic dungeon", "Neutral raid", "Keep", "Relic keep", "Relic Hunt" };
        RecordOutcome.ItemsSource = new[]
        {
            "All outcomes", "In progress", "Boss defeated", "Failed rally", "Stopped by player", "Route blocked", "Timed out",
            "Defended (timeout)", "Captured", "Captured / returned", "Relic taken", "Interrupted", "Ended (unconfirmed)", "Encounter unavailable",
        };
        RecordRealm.SelectedIndex = RecordKind.SelectedIndex = RecordOutcome.SelectedIndex = 0;

        foreach (ComboBox filter in new[] { RecordRealm, RecordKind, RecordOutcome })
            filter.SelectionChanged += async (_, _) =>
            {
                _recordPage = 0;
                await RefreshRecordsAsync();
            };
        RecordSearch.TextChanged += (_, _) =>
        {
            _recordDebounce.Stop();
            _recordDebounce.Start();
        };
        _recordDebounce.Tick += async (_, _) =>
        {
            _recordDebounce.Stop();
            _recordPage = 0;
            await RefreshRecordsAsync();
        };
        RecordRefresh.Click += async (_, _) => await RefreshRecordsAsync();
        RecordDeleteAll.Click += async (_, _) => await DeleteAllRecordsAsync();
        RecordPrevious.Click += async (_, _) =>
        {
            _recordPage = Math.Max(0, _recordPage - 1);
            await RefreshRecordsAsync();
        };
        RecordNext.Click += async (_, _) =>
        {
            _recordPage++;
            await RefreshRecordsAsync();
        };
        RecordGrid.SelectionChanged += (_, _) =>
            RecordDetails.Text = RecordGrid.SelectedItem is EventRecordRow row
                ? row.Record.Details + "\r\nEvent: " + row.Record.EventId + " | Record: " + row.Record.Id
                : string.Empty;
        RecordStatus.Text = "Event history is saved separately from accounts and the Realm Exchange. Refresh to read records.";
    }

    private static string Filter(ComboBox box)
    {
        string value = box.SelectedIndex <= 0 ? string.Empty : box.SelectedItem?.ToString() ?? string.Empty;
        // The ledger still stores this kind as "Relic"; the rows and the filter show "Relic Hunt".
        return value == "Relic Hunt" ? "Relic" : value;
    }

    private async Task RefreshRecordsAsync()
    {
        int request = ++_recordRequest;
        string realm = Filter(RecordRealm), kind = Filter(RecordKind), outcome = Filter(RecordOutcome), search = RecordSearch.Text.Trim();
        int page = _recordPage;
        RecordRefresh.IsEnabled = RecordNext.IsEnabled = RecordPrevious.IsEnabled = false;
        RecordStatus.Text = "Reading event records…";
        try
        {
            var result = await Task.Run(() => RealmEventRecordStore.Read(_install.EventRecords, realm, kind, outcome, search, page, RecordPageSize));
            if (request != _recordRequest) return;
            if (page > 0 && result.Rows.Count == 0)
            {
                _recordPage = 0;
                await RefreshRecordsAsync();
                return;
            }

            SetGridItems(RecordGrid, result.Rows.Select(r => new EventRecordRow(r)).ToList());
            RecordDetails.Text = result.Rows.Count == 0
                ? "No matching records. Older events may have incomplete evidence; interrupted is not a defeat."
                : result.Rows[0].Details;
            RecordPrevious.IsEnabled = page > 0;
            RecordNext.IsEnabled = (page + 1) * RecordPageSize < result.Total;
            RecordStatus.Text = $"{result.Total:N0} matching records · Page {page + 1} · newest first · saved across restarts";
        }
        catch (Exception ex) when (ex is SQLiteException or IOException or UnauthorizedAccessException)
        {
            if (request == _recordRequest) RecordStatus.Text = "Could not read records: " + ex.Message;
        }
        finally
        {
            if (request == _recordRequest) RecordRefresh.IsEnabled = true;
        }
    }

    // Clears the event history only (its own ledger file). Characters, bots and the game database are never
    // touched; an event still running reappears at the server's next save.
    private async Task DeleteAllRecordsAsync()
    {
        if (MessageBox.Show(this,
                "Delete every Realm Records entry?" + Environment.NewLine + Environment.NewLine +
                "This only clears the launcher's event history. It does not change any game data (characters, bots or the game database). An event that is still running will be listed again when the server next saves it.",
                "Delete all records", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        RecordDeleteAll.IsEnabled = false;
        try
        {
            int deleted = await Task.Run(() => RealmEventRecordStore.DeleteAll(_install.EventRecords));
            _recordPage = 0;
            await RefreshRecordsAsync();
            RecordStatus.Text = $"Deleted {deleted:N0} records. Game data was not changed.";
        }
        catch (Exception ex) when (ex is SQLiteException or IOException or UnauthorizedAccessException)
        {
            RecordStatus.Text = "Could not delete records: " + ex.Message;
        }
        finally
        {
            RecordDeleteAll.IsEnabled = true;
        }
    }
}
