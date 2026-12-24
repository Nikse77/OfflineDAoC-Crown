using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Windows;
using OfflineDaoc.Dashboard.Desktop.Web;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// Owner 2026-11-11: the dashboard in client mode (<c>--client</c>) for a computer that only plays. Server address, account
/// and password, whether the server answers, whether the game client is already running, and ENTER REALM. It reads no
/// database and no server file: the server is probed when CHECK or ENTER REALM is pressed, the game client state and the game
/// client update status when the window is activated and at start (the status check downloads nothing; UPDATE does).
/// </summary>
public partial class ClientWindow : Window
{
    private const int GamePort = 10300;
    private const int ProbeTimeoutMilliseconds = 3000;
    private const int GameClientCheckMilliseconds = 10_000;

    private readonly Install _install;
    private readonly ClientLauncher _client;
    private bool _busy;
    private bool _gameClientCheckBusy;
    private bool _gmStatusBusy;
    private long _nextGameClientCheck;

    internal ClientWindow(Install install)
    {
        InitializeComponent();
        _install = install;
        _client = new ClientLauncher(install);
        ClientVersionText.Text = FormatVersion(OfflineDaoc.Launcher.AppVersion.Current,
            OfflineDaoc.Launcher.AppVersion.Commit, OfflineDaoc.Launcher.AppVersion.BuildTime);

        AddressBox.Text = ServerAddress.Read(install.Runtime);
        (string account, string password) = ClientCredentials.Read(install.Runtime);
        AccountBox.Text = account;
        PasswordBox.Password = password;
        SetConnectionPanelVisible(string.IsNullOrWhiteSpace(account) || string.IsNullOrEmpty(password));

        ConnectionToggle.Click += async (_, _) =>
        {
            SetConnectionPanelVisible(ConnectionPanel.Visibility != Visibility.Visible);
            if (ConnectionPanel.Visibility == Visibility.Visible)
                await RefreshGmStatusAsync();
        };
        AccountBox.LostFocus += async (_, _) => await RefreshGmStatusAsync();
        AddressBox.LostFocus += async (_, _) => await RefreshGmStatusAsync();
        CheckButton.Click += async (_, _) => await CheckServerAsync();
        UpdateButton.Click += async (_, _) => await UpdateAsync();
        EnterButton.Click += async (_, _) => await EnterRealmAsync();
        NewClientButton.Click += async (_, _) => await StartNewClientAsync();
        Activated += async (_, _) =>
        {
            ShowGameState();
            _ = RefreshGmStatusAsync();
            await RefreshGameClientStatusAsync();
        };
        Loaded += async (_, _) =>
        {
            _ = RefreshServerVersionsAsync();
            _ = RefreshGmStatusAsync();
            await RefreshGameClientStatusAsync(force: true);
        };
        ShowGameState();
    }

    /// <summary>The server address, account and password are only shown when the person asks for them.</summary>
    private void SetConnectionPanelVisible(bool visible)
    {
        ConnectionPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        ConnectionToggle.Content = visible ? "HIDE SERVER CONNECTION" : "SERVER CONNECTION";
    }

    /// <summary>
    /// The dashboard and server builds are read from the running dashboard's capabilities. The client-only
    /// program may be on another computer, so there is no server file to read here.
    /// </summary>
    private async Task RefreshServerVersionsAsync()
    {
        string address = AddressBox.Text.Trim();
        if (!ServerAddress.IsValid(address))
        {
            ClearServerVersions();
            return;
        }

        DashboardVersionText.Text = "checking…";
        ServerVersionText.Text = "checking…";
        try
        {
            using var http = new HttpClient
            {
                BaseAddress = new Uri($"http://{address}:{ClientUpdate.WebPort}"),
                Timeout = TimeSpan.FromSeconds(4),
            };
            DashboardCapabilities? capabilities = await http.GetFromJsonAsync<DashboardCapabilities>("/api/v1/capabilities");
            DashboardVersionText.Text = capabilities == null
                ? "not available" : FormatVersion(capabilities.Version, capabilities.Commit, capabilities.BuildTime);
            ServerVersionText.Text = capabilities == null
                ? "not available" : FormatVersion(capabilities.ServerVersion, capabilities.ServerCommit, capabilities.ServerBuildTime);
        }
        catch (Exception)
        {
            DashboardVersionText.Text = "not available";
            ServerVersionText.Text = "not available";
        }
    }

    private void ClearServerVersions()
    {
        DashboardVersionText.Text = "—";
        ServerVersionText.Text = "—";
    }

    private static string FormatVersion(string? version, string? commit, string? build) =>
        $"{version ?? "—"}  ·  commit {commit ?? "—"}  ·  build {build ?? "—"}";

    private async Task<bool> CheckServerAsync()
    {
        string address = AddressBox.Text.Trim();
        if (!ServerAddress.IsValid(address))
        {
            SetServer("INVALID ADDRESS", "Bad");
            return false;
        }

        SetServer("CHECKING…", "Gold");
        bool reachable = false;
        try
        {
            using var tcp = new TcpClient();
            using var timeout = new CancellationTokenSource(ProbeTimeoutMilliseconds);
            await tcp.ConnectAsync(address, GamePort, timeout.Token);
            reachable = tcp.Connected;
        }
        catch (Exception) { /* unreachable, refused, timed out or unknown host: all the same answer */ }

        SetServer(reachable ? "SERVER REACHABLE" : "SERVER NOT REACHABLE", reachable ? "Ok" : "Bad");
        if (reachable)
            _ = RefreshServerVersionsAsync();
        else
            ClearServerVersions();
        return reachable;
    }

    private void SetServer(string text, string brush)
    {
        ServerText.Text = text;
        ServerText.Foreground = (System.Windows.Media.Brush)FindResource(brush);
    }

    /// <summary>
    /// UPDATE (owner 2026-11-24, extended 2026-11-26): first the game client files listed by the server (the game must be closed), then this
    /// program's own files. The game client update does not restart anything; this program restarts only when its own files changed.
    /// </summary>
    private async Task UpdateAsync()
    {
        if (_busy) return;
        _busy = true;
        EnterButton.IsEnabled = NewClientButton.IsEnabled = CheckButton.IsEnabled = UpdateButton.IsEnabled = false;
        NoticeText.Foreground = (System.Windows.Media.Brush)FindResource("Muted");
        NoticeText.Text = "Checking every file against the server…";
        bool restarting = false;
        try
        {
            GameClientCheckResult game = await GameClientUpdater.UpdateAsync(_install);
            UpdateResult result = await ClientUpdater.RunAsync(_install, verifyAll: true);
            if (result.Outcome == UpdateOutcome.Restarting)
            {
                restarting = true;
                Application.Current.Shutdown();
                return;
            }

            if (result.Outcome != UpdateOutcome.UpToDate)
            {
                NoticeText.Foreground = (System.Windows.Media.Brush)FindResource("Bad");
                NoticeText.Text = result.Message;
            }
            else if (game.Status is GameClientStatus.GameRunning or GameClientStatus.Failed)
            {
                NoticeText.Foreground = (System.Windows.Media.Brush)FindResource("Bad");
                NoticeText.Text = game.Message;
            }
            else if (game.Changed)
            {
                NoticeText.Foreground = (System.Windows.Media.Brush)FindResource("Ok");
                NoticeText.Text = game.Message;
            }
            else
            {
                NoticeText.Foreground = (System.Windows.Media.Brush)FindResource("Ok");
                NoticeText.Text = result.Message;
            }
        }
        finally
        {
            _busy = false;
            if (!restarting)
            {
                EnterButton.IsEnabled = NewClientButton.IsEnabled = CheckButton.IsEnabled = UpdateButton.IsEnabled = true;
                await RefreshGameClientStatusAsync(force: true);
            }
        }
    }

    /// <summary>
    /// Owner 2026-11-26: the status line under the game state. It only checks (it downloads nothing): when the server's list version or a
    /// listed file differs, it says that UPDATE is needed.
    /// </summary>
    private async Task RefreshGameClientStatusAsync(bool force = false)
    {
        if (_gameClientCheckBusy || _busy) return;
        long now = Environment.TickCount64;
        if (!force && now < _nextGameClientCheck) return;
        _nextGameClientCheck = now + GameClientCheckMilliseconds;
        _gameClientCheckBusy = true;
        GameClientText.Foreground = (System.Windows.Media.Brush)FindResource("Muted");
        GameClientText.Text = "Game client: checking…";
        try
        {
            GameClientCheckResult result = await GameClientUpdater.CheckAsync(_install);
            GameClientText.Text = result.Message;
            GameClientText.Foreground = (System.Windows.Media.Brush)FindResource(result.Status switch
            {
                GameClientStatus.UpdateAvailable => "Gold",
                GameClientStatus.GameRunning => "Bad",
                GameClientStatus.NoGameClient => "Bad",
                GameClientStatus.Failed => "Bad",
                _ => "Muted",
            });
        }
        catch (Exception)
        {
            GameClientText.Text = "Game client: check failed.";
            GameClientText.Foreground = (System.Windows.Media.Brush)FindResource("Bad");
        }
        finally
        {
            _gameClientCheckBusy = false;
        }
    }

    /// <summary>
    /// The server dashboard decides whether this account may use ENTER AS GM and whether GM is already on. The client sends only the
    /// account (no password); the dashboard changes only the one account named in its options.
    /// </summary>
    private async Task RefreshGmStatusAsync()
    {
        if (_busy || _gmStatusBusy) return;
        string address = AddressBox.Text.Trim();
        string account = AccountBox.Text.Trim();
        if (!ServerAddress.IsValid(address) || string.IsNullOrWhiteSpace(account))
        {
            EnterAsGm.IsEnabled = false;
            EnterAsGm.IsChecked = false;
            GmStatusText.Foreground = (System.Windows.Media.Brush)FindResource("Muted");
            GmStatusText.Text = "GM access: enter the server and the account first.";
            return;
        }

        _gmStatusBusy = true;
        try
        {
            GmAccessStatus? status = await ReadGmStatusAsync();
            if (_busy) return;
            if (status == null)
            {
                EnterAsGm.IsEnabled = false;
                EnterAsGm.IsChecked = false;
                GmStatusText.Foreground = (System.Windows.Media.Brush)FindResource("Bad");
                GmStatusText.Text = "GM access: the server's web dashboard did not answer.";
                return;
            }

            bool usable = status.Allowed && string.IsNullOrEmpty(status.Reason);
            EnterAsGm.IsEnabled = usable;
            if (!EnterAsGm.IsKeyboardFocusWithin)
                EnterAsGm.IsChecked = usable && status.Enabled;
            GmStatusText.Foreground = (System.Windows.Media.Brush)FindResource(usable ? "Muted" : "Bad");
            GmStatusText.Text = !string.IsNullOrEmpty(status.Reason) ? status.Reason
                : status.Enabled ? "This account is a GM. Untick to enter as a player."
                : "Tick to enter as a GM. The account must be offline.";
        }
        finally
        {
            _gmStatusBusy = false;
        }
    }

    private async Task<GmAccessStatus?> ReadGmStatusAsync()
    {
        string address = AddressBox.Text.Trim();
        string account = AccountBox.Text.Trim();
        if (!ServerAddress.IsValid(address) || string.IsNullOrWhiteSpace(account))
            return null;
        try
        {
            using var http = new HttpClient
            {
                BaseAddress = new Uri($"http://{address}:{ClientUpdate.WebPort}"),
                Timeout = TimeSpan.FromSeconds(10),
            };

            // The GM status is answered from the dashboard's last picture. Refresh it first,
            // otherwise an account that has just logged out still looks online.
            using (HttpResponseMessage refresh = await http.PostAsync(GmAccess.RefreshPath, content: null))
            {
                if (!refresh.IsSuccessStatusCode)
                    return null;
            }

            return await http.GetFromJsonAsync<GmAccessStatus>(
                $"{GmAccess.FullPath}?account={Uri.EscapeDataString(account)}");
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task<bool> SetGmAsync(bool enabled)
    {
        string address = AddressBox.Text.Trim();
        string account = AccountBox.Text.Trim();
        try
        {
            using var http = new HttpClient
            {
                BaseAddress = new Uri($"http://{address}:{ClientUpdate.WebPort}"),
                Timeout = TimeSpan.FromSeconds(8),
            };
            using HttpResponseMessage response = await http.PostAsJsonAsync(
                GmAccess.FullPath, new GmAccessRequest(account, enabled));
            if (response.IsSuccessStatusCode)
            {
                GmStatusText.Foreground = (System.Windows.Media.Brush)FindResource("Muted");
                GmStatusText.Text = enabled
                    ? "GM access is on for this account."
                    : "GM access is off for this account.";
                return true;
            }

            GmAccessProblem? problem = null;
            try { problem = await response.Content.ReadFromJsonAsync<GmAccessProblem>(); }
            catch (Exception) { /* the status code is still a clear refusal */ }
            NoticeText.Text = problem?.Message ?? $"The server refused the GM setting ({(int)response.StatusCode}).";
            return false;
        }
        catch (Exception exception)
        {
            NoticeText.Text = "GM access: " + exception.Message;
            return false;
        }
    }

    private async Task EnterRealmAsync()
    {
        if (_busy) return;
        _busy = true;
        EnterButton.IsEnabled = NewClientButton.IsEnabled = CheckButton.IsEnabled = UpdateButton.IsEnabled = false;
        NoticeText.Foreground = (System.Windows.Media.Brush)FindResource("Bad");
        NoticeText.Text = string.Empty;
        try
        {
            string address = AddressBox.Text.Trim();
            string account = AccountBox.Text.Trim();
            string password = PasswordBox.Password;
            if (!ServerAddress.IsValid(address)) { NoticeText.Text = "Enter the server's host name or IP address."; return; }
            if (!ClientCredentials.IsValid(account, password))
            {
                NoticeText.Text = "Enter the account and the password (up to 20 characters each).";
                return;
            }

            if (GameIsRunning())
            {
                ShowGameState();
                NoticeText.Text = "The game is already running.";
                return;
            }

            bool enterAsGm = EnterAsGm.IsChecked == true;
            if (!await CheckServerAsync())
            {
                NoticeText.Text = $"The server does not answer on {address}:{GamePort}. Is it running, and is the firewall open?";
                return;
            }

            ServerAddress.Write(_install.Runtime, address);
            ClientCredentials.WriteIfChanged(_install.Runtime, account, password);

            GmAccessStatus? gm = await ReadGmStatusAsync();
            if (enterAsGm)
            {
                if (gm == null)
                {
                    NoticeText.Text = "GM access: the server's web dashboard did not answer.";
                    return;
                }
                if (!gm.Allowed || !string.IsNullOrEmpty(gm.Reason))
                {
                    NoticeText.Text = string.IsNullOrEmpty(gm.Reason)
                        ? "This account is not allowed to enter as a GM."
                        : gm.Reason;
                    return;
                }
                if (!gm.Enabled && !await SetGmAsync(true))
                    return;
            }
            else if (gm?.Enabled == true && !await SetGmAsync(false))
            {
                return;
            }

            _client.LaunchClassic();
            SetConnectionPanelVisible(false);
            ShowGameState();
        }
        catch (Exception exception)
        {
            NoticeText.Text = exception.Message;
        }
        finally
        {
            _busy = false;
            EnterButton.IsEnabled = NewClientButton.IsEnabled = CheckButton.IsEnabled = UpdateButton.IsEnabled = true;
        }
    }

    /// <summary>
    /// NEW CLIENT (owner 2026-12-24): one button that brings the new client up to date with the server and starts it with the server and the
    /// account of this window. The original game client is not touched and may be running.
    /// </summary>
    private async Task StartNewClientAsync()
    {
        if (_busy) return;
        _busy = true;
        EnterButton.IsEnabled = NewClientButton.IsEnabled = CheckButton.IsEnabled = UpdateButton.IsEnabled = false;
        NoticeText.Foreground = (System.Windows.Media.Brush)FindResource("Bad");
        NoticeText.Text = string.Empty;
        try
        {
            string address = AddressBox.Text.Trim();
            string account = AccountBox.Text.Trim();
            string password = PasswordBox.Password;
            if (!ServerAddress.IsValid(address)) { NoticeText.Text = "Enter the server's host name or IP address."; return; }
            if (!ClientCredentials.IsValid(account, password))
            {
                NoticeText.Text = "Enter the account and the password (up to 20 characters each).";
                return;
            }

            if (GameClientUpdater.IsNewClientRunning(_install))
            {
                NoticeText.Text = "The new client is already running.";
                return;
            }

            if (!await CheckServerAsync())
            {
                NoticeText.Text = $"The server does not answer on {address}:{GamePort}. Is it running, and is the firewall open?";
                return;
            }

            ServerAddress.Write(_install.Runtime, address);
            ClientCredentials.WriteIfChanged(_install.Runtime, account, password);

            NoticeText.Foreground = (System.Windows.Media.Brush)FindResource("Muted");
            NoticeText.Text = "New client: checking for an update…";
            GameClientCheckResult update = await GameClientUpdater.UpdateNewClientAsync(_install);
            bool ready = update.Status is GameClientStatus.UpToDate or GameClientStatus.Local;
            NoticeText.Foreground = (System.Windows.Media.Brush)FindResource(ready ? "Muted" : "Bad");
            NoticeText.Text = update.Status == GameClientStatus.Local ? string.Empty : update.Message;
            if (!ready) return;

            _client.LaunchNewClient();
            SetConnectionPanelVisible(false);
        }
        catch (Exception exception)
        {
            NoticeText.Foreground = (System.Windows.Media.Brush)FindResource("Bad");
            NoticeText.Text = exception.Message;
        }
        finally
        {
            _busy = false;
            EnterButton.IsEnabled = NewClientButton.IsEnabled = CheckButton.IsEnabled = UpdateButton.IsEnabled = true;
        }
    }

    private void ShowGameState() =>
        GameText.Text = GameIsRunning() ? "GAME RUNNING" : _client.ClassicAvailable ? "Game not running" : "Game client not found in this installation";

    /// <summary>The bootstrap (connect.exe) or the game process of this installation's client folder.</summary>
    private bool GameIsRunning() => GameClientUpdater.IsGameRunning(_client.ClassicDirectory);
}

/// <summary>The fields of the dashboard's /api/v1/capabilities that the client window shows.</summary>
internal sealed record DashboardCapabilities(string? Version, string? Commit, string? BuildTime,
    string? ServerVersion, string? ServerCommit, string? ServerBuildTime);
