using System.Windows;
using System.Windows.Controls;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>The "Realm Exchange" tab: what the bots and players have for sale, read on demand.</summary>
public partial class MainWindow
{
    private readonly List<AuctionRow> _auctions = [];
    private string _exchangeRealm = "Albion";
    private bool _refreshingExchange;
    private SalesWindow? _salesLedger;

    private void SetUpExchange()
    {
        ExchangeSearch.TextChanged += (_, _) => ApplyAuctionFilter();
        foreach (var (button, realm) in new[] { (ExchangeAlbion, "Albion"), (ExchangeMidgard, "Midgard"), (ExchangeHibernia, "Hibernia") })
        {
            string name = realm;
            button.Click += (_, _) =>
            {
                _exchangeRealm = name;
                ApplyAuctionFilter();
            };
        }

        ExchangeRefresh.Click += async (_, _) => await RefreshRealmExchangeAsync();
        ExchangeSales.Click += (_, _) =>
        {
            if (_salesLedger == null || !_salesLedger.IsLoaded)
            {
                _salesLedger = new SalesWindow(_reader) { Owner = this };
                _salesLedger.Show();
            }
            else
            {
                _salesLedger.WindowState = WindowState.Normal;
                _salesLedger.Activate();
            }
        };
        HighlightExchangeRealm();
    }

    private void HighlightExchangeRealm()
    {
        foreach (var (button, realm) in new[] { (ExchangeAlbion, "Albion"), (ExchangeMidgard, "Midgard"), (ExchangeHibernia, "Hibernia") })
        {
            bool active = realm == _exchangeRealm;
            button.BorderBrush = active ? Res("Gold") : Res("Line");
            button.Background = active ? Res("Panel2") : Res("Panel");
        }
    }

    private void ApplyAuctionFilter()
    {
        if (ExchangeGrid == null) return;
        string search = ExchangeSearch.Text.Trim();
        HighlightExchangeRealm();
        SetGridItems(ExchangeGrid, _auctions
            .Where(row => row.State.Equals(_exchangeRealm, StringComparison.OrdinalIgnoreCase) &&
                          (search.Length == 0 || $"{row.ItemName} {row.Seller} {row.State}".Contains(search, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(row => row.ItemName, StringComparer.OrdinalIgnoreCase)
            .ToList());
    }

    private async Task RefreshRealmExchangeAsync()
    {
        if (_refreshingExchange) return;
        _refreshingExchange = true;
        ExchangeRefresh.IsEnabled = false;
        ExchangeRefresh.Content = "READING EXCHANGE…";
        SetFooter("Reading the Realm Exchange inventory…");
        try
        {
            List<AuctionRow> auctions = await Task.Run(_reader.ReadRealmExchange);
            _auctions.Clear();
            _auctions.AddRange(auctions);
            ApplyAuctionFilter();
            SetFooter($"Realm Exchange {_auctions.Count:N0} listings • Exchange updated {DateTime.Now:T}");
        }
        catch (Exception exception)
        {
            SetFooter($"Realm Exchange refresh failed: {exception.Message}");
        }
        finally
        {
            _refreshingExchange = false;
            ExchangeRefresh.Content = "REFRESH REALM EXCHANGE";
            ExchangeRefresh.IsEnabled = true;
        }
    }
}
