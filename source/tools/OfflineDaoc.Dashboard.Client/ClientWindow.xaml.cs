using System.Diagnostics;
using System.Net.Sockets;
using System.Windows;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// Owner 2026-11-11: the dashboard in client mode (<c>--client</c>) for a computer that only plays. Server address, account
/// and password, whether the server answers, whether the game client is already running, and ENTER REALM. It reads no
/// database and no server file, and nothing in it refreshes by itself: the server is probed when CHECK or ENTER REALM is
/// pressed, the game client when the window is activated.
/// </summary>
public partial class ClientWindow : Window
{
    private const int GamePort = 10300;
    private const int ProbeTimeoutMilliseconds = 3000;

    private readonly Install _install;
    private readonly ClientLauncher _client;
    private bool _busy;

    internal ClientWindow(Install install)
    {
        InitializeComponent();
        _install = install;
        _client = new ClientLauncher(install);
        VersionText.Text = $"VERSION {OfflineDaoc.Launcher.AppVersion.Current}";

        AddressBox.Text = ServerAddress.Read(install.Runtime);
        (string account, string password) = ClientCredentials.Read(install.Runtime);
        AccountBox.Text = account;
        PasswordBox.Password = password;

        CheckButton.Click += async (_, _) => await CheckServerAsync();
        UpdateButton.Click += async (_, _) => await UpdateAsync();
        EnterButton.Click += async (_, _) => await EnterRealmAsync();
        Activated += (_, _) => ShowGameState();
        ShowGameState();
    }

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
        return reachable;
    }

    private void SetServer(string text, string brush)
    {
        ServerText.Text = text;
        ServerText.Foreground = (System.Windows.Media.Brush)FindResource(brush);
    }

    /// <summary>
    /// UPDATE (owner 2026-11-24): checks the hash of every file of this program against the server's and fetches what is missing or different,
    /// whatever the version. When something was fetched the program restarts by itself; otherwise the answer is shown here.
    /// </summary>
    private async Task UpdateAsync()
    {
        if (_busy) return;
        _busy = true;
        EnterButton.IsEnabled = CheckButton.IsEnabled = UpdateButton.IsEnabled = false;
        NoticeText.Foreground = (System.Windows.Media.Brush)FindResource("Muted");
        NoticeText.Text = "Checking every file against the server…";
        bool restarting = false;
        try
        {
            UpdateResult result = await ClientUpdater.RunAsync(_install, verifyAll: true);
            if (result.Outcome == UpdateOutcome.Restarting)
            {
                restarting = true;
                Application.Current.Shutdown();
                return;
            }

            NoticeText.Foreground = (System.Windows.Media.Brush)FindResource(result.Outcome == UpdateOutcome.UpToDate ? "Ok" : "Bad");
            NoticeText.Text = result.Message;
        }
        finally
        {
            _busy = false;
            if (!restarting) EnterButton.IsEnabled = CheckButton.IsEnabled = UpdateButton.IsEnabled = true;
        }
    }

    private async Task EnterRealmAsync()
    {
        if (_busy) return;
        _busy = true;
        EnterButton.IsEnabled = CheckButton.IsEnabled = UpdateButton.IsEnabled = false;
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

            if (!await CheckServerAsync())
            {
                NoticeText.Text = $"The server does not answer on {address}:{GamePort}. Is it running, and is the firewall open?";
                return;
            }

            ServerAddress.Write(_install.Runtime, address);
            ClientCredentials.WriteIfChanged(_install.Runtime, account, password);
            _client.LaunchClassic();
            ShowGameState();
        }
        catch (Exception exception)
        {
            NoticeText.Text = exception.Message;
        }
        finally
        {
            _busy = false;
            EnterButton.IsEnabled = CheckButton.IsEnabled = UpdateButton.IsEnabled = true;
        }
    }

    private void ShowGameState() =>
        GameText.Text = GameIsRunning() ? "GAME RUNNING" : _client.ClassicAvailable ? "Game not running" : "Game client not found in this installation";

    /// <summary>The bootstrap (connect.exe) or the game process of this installation's client folder.</summary>
    private bool GameIsRunning()
    {
        string directory = _client.ClassicDirectory.TrimEnd('\\') + "\\";
        foreach (string name in new[] { "connect", "game" })
        {
            foreach (Process process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    try
                    {
                        string? path = process.MainModule?.FileName;
                        if (path != null && path.StartsWith(directory, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    catch (Exception) { /* a process we may not inspect is not ours */ }
                }
            }
        }

        return false;
    }
}
