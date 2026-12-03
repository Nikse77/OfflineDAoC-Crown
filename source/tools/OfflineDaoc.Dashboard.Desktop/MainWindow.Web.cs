using System.Windows;
using OfflineDaoc.Dashboard.Desktop.Web;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// The web service switches of the OPTIONS tab (owner 2026-11-18). The service stays off until the owner turns it on (the client-only
/// program is a separate one and has none). The actions of the web (phase 2) work through
/// the same objects as this window's buttons; <see cref="WebWindowBridge"/> tells the window what changed.
/// </summary>
public partial class MainWindow
{
    private const string WebOffText = "Off. Turn it on to open the dashboard in a browser on the local network.";
    private const string WebActionsOffText = "Off. Turn it on to let the web dashboard start and stop the server, make and delete bots, and so on (it needs the key below).";

    private WebService? _web;
    private WebSettings _webSettings = new();

    private void SetUpWeb()
    {
        _webSettings = WebSettings.Load(_install.Runtime);
        WebServiceEnabled.IsChecked = _webSettings.ServiceEnabled;
        WebServiceEnabled.Click += async (_, _) => await ApplyWebSettingAsync();
        WebActionsEnabled.IsChecked = _webSettings.ActionsEnabled;
        WebActionsEnabled.Click += (_, _) => ApplyWebActionsSetting();
        WebKeyCopy.Click += (_, _) => CopyWebKey();
        WebKeyRegenerate.Click += (_, _) => RegenerateWebKey();
        GmAccountBox.Text = _webSettings.GmAccount;
        GmAccountBox.LostFocus += (_, _) => SaveGmAccount();
        GmAccountBox.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
                SaveGmAccount();
        };
        WebStatus.Text = WebOffText;
        ShowWebActionsState();
        // Closed runs on the window's thread. StopAsync must not run on it: its awaits come back to that thread, which would be waiting for
        // them, and the process never ended once the window was closed with the service on (2026-11-18). It runs on the pool, and a request
        // that waits for this thread cannot hold the close for more than a few seconds.
        Closed += (_, _) =>
        {
            if (_web is { } web) Task.Run(web.StopAsync).Wait(TimeSpan.FromSeconds(5));
        };
        Closed += (_, _) => SaveGmAccount();
        _ = StartWebIfEnabledAsync();
    }

    private async Task StartWebIfEnabledAsync()
    {
        if (!_webSettings.ServiceEnabled)
            return;
        await StartWebAsync();
    }

    private async Task StartWebAsync()
    {
        _web ??= new WebService(_install, _server, _roster, _settings, new WebWindowBridge(this), () => _webSettings);
        (bool started, string message) = await _web.StartAsync();
        WebStatus.Text = started
            ? $"On: open {message} in a browser on the local network (REFRESH is a button of the page)."
            : message;
        if (!started)
        {
            await _web.StopAsync();
            _web = null;
        }
    }

    private async Task ApplyWebSettingAsync()
    {
        bool wanted = WebServiceEnabled.IsChecked == true;
        WebServiceEnabled.IsEnabled = false;
        try
        {
            if (wanted)
            {
                await StartWebAsync();
                wanted = _web != null;
            }
            else if (_web != null)
            {
                await _web.StopAsync();
                _web = null;
                WebStatus.Text = WebOffText;
            }

            WebServiceEnabled.IsChecked = wanted;
            _webSettings.ServiceEnabled = wanted;
            _webSettings.Save(_install.Runtime);
            ShowWebActionsState();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WebStatus.Text = "The setting could not be saved: " + ex.Message;
        }
        finally
        {
            WebServiceEnabled.IsEnabled = true;
        }
    }

    /// <summary>The actions switch: turning it on makes the key the first time; the key stays when it is turned off.</summary>
    private void ApplyWebActionsSetting()
    {
        bool wanted = WebActionsEnabled.IsChecked == true;
        try
        {
            _webSettings.ActionsEnabled = wanted;
            if (wanted) _webSettings.EnsureKey();
            _webSettings.Save(_install.Runtime);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WebActionsStatus.Text = "The setting could not be saved: " + ex.Message;
            return;
        }

        ShowWebActionsState();
    }

    /// <summary>The account the client window may turn into a GM; empty means this server's own account.</summary>
    private void SaveGmAccount()
    {
        string value = GmAccountBox.Text.Trim();
        if (value == _webSettings.GmAccount)
            return;
        try
        {
            _webSettings.GmAccount = value;
            _webSettings.Save(_install.Runtime);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WebActionsStatus.Text = "The GM account could not be saved: " + ex.Message;
        }
    }

    private void ShowWebActionsState()
    {
        WebActionsKey.Text = _webSettings.AdminKey;
        WebKeyCopy.IsEnabled = _webSettings.AdminKey.Length > 0;
        WebKeyRegenerate.IsEnabled = _webSettings.AdminKey.Length > 0;
        WebActionsStatus.Text = !_webSettings.ActionsEnabled ? WebActionsOffText
            : !_webSettings.ServiceEnabled ? "On, but the web dashboard above is off: the actions work only while it is on."
            : "On: the page asks for the key below before it shows its action buttons.";
    }

    private void CopyWebKey()
    {
        if (_webSettings.AdminKey.Length == 0) return;
        try
        {
            Clipboard.SetText(_webSettings.AdminKey);
            WebActionsStatus.Text = "The key is on the clipboard.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            WebActionsStatus.Text = "The clipboard is busy; select the key and copy it by hand.";
        }
    }

    private void RegenerateWebKey()
    {
        if (MessageBox.Show(this, "Make a new key? The old one stops working at once, in every browser that holds it.",
                "Regenerate the web actions key", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        try
        {
            _webSettings.AdminKey = string.Empty;
            _webSettings.EnsureKey();
            _webSettings.Save(_install.Runtime);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WebActionsStatus.Text = "The key could not be saved: " + ex.Message;
            return;
        }

        ShowWebActionsState();
        WebActionsStatus.Text = "A new key was made. " + WebActionsStatus.Text;
    }

    /// <summary>What the web actions ask of this window; each call runs on the window's own thread.</summary>
    private sealed class WebWindowBridge(MainWindow window) : IWebWindow
    {
        public async Task<string?> BusyReasonAsync() => await window.Dispatcher.InvokeAsync(() =>
            window._generatingBot ? "The window is creating bots."
            : window._savingOptions ? "The window is saving an option."
            : window._resettingKeepsRelics ? "The window is resetting keeps and relics."
            : window._eventRequestPending ? "The window is sending an event request."
            : null);

        public async Task ServerStartingAsync() => await window.Dispatcher.InvokeAsync(() =>
        {
            window.ShowStartingState();
            window._serverReadinessPoll.Stop();
            window._serverReadinessPoll.Start();
        });

        public async Task ServerStoppingAsync() => await window.Dispatcher.InvokeAsync(window.ShowStoppingState);

        public async Task RefreshAsync() => await await window.Dispatcher.InvokeAsync(() => window.RefreshDashboardAsync());

        public async Task PopulationSettingsChangedAsync() =>
            await window.Dispatcher.InvokeAsync(window.ReloadPopulationSettings);

        public double AvailableMemoryGb() => AvailableMemoryBytes() / 1024d / 1024d / 1024d;

        public async Task NoteKeepRelicResetAsync(DateTime resetUtc) => await window.Dispatcher.InvokeAsync(() =>
        {
            window._reader.NoteKeepRelicReset(resetUtc);
            window._rvrWorld = null;
        });
    }
}
