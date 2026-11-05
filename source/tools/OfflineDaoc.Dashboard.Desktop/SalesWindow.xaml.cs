using System.Windows;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>The 50 most recently completed Realm Exchange sales: an on-demand, read-only view with no polling.</summary>
public partial class SalesWindow : Window
{
    private readonly SnapshotReader _reader;
    private List<SaleRow> _rows = [];
    private bool _loading;

    internal SalesWindow(SnapshotReader reader)
    {
        _reader = reader;
        InitializeComponent();
        RealmBox.ItemsSource = new[] { "All realms", "Albion", "Midgard", "Hibernia" };
        RealmBox.SelectedIndex = 0;
        RealmBox.SelectionChanged += (_, _) => BindRows();
        RefreshButton.Click += async (_, _) => await RefreshAsync();
        ContentRendered += async (_, _) => await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (_loading) return;
        _loading = true;
        RefreshButton.IsEnabled = false;
        StatusText.Text = "Reading completed sales…";
        try
        {
            List<SaleRow> rows = await Task.Run(_reader.ReadSales);
            if (!IsLoaded) return;
            _rows = rows;
            BindRows();
        }
        catch (Exception error)
        {
            if (IsLoaded) StatusText.Text = "Could not refresh sale history: " + error.Message;
        }
        finally
        {
            _loading = false;
            if (IsLoaded) RefreshButton.IsEnabled = true;
        }
    }

    private void BindRows()
    {
        string selected = RealmBox.SelectedItem?.ToString() ?? "All realms";
        List<SaleRow> visible = _rows.Where(row => selected == "All realms" || row.Realm == selected).ToList();
        MainWindow.SetGridItems(SalesGrid, visible);
        StatusText.Text = _rows.Count == 0
            ? "No completed sales recorded yet. Tracking begins with the updated server; earlier trades cannot be reconstructed."
            : $"Showing {visible.Count} of the latest {_rows.Count} recorded sales across all realms. Refresh reads history only; no automatic polling.";
    }
}
