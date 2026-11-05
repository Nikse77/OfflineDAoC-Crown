using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OfflineDaoc.Launcher;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// The launcher's dashboard in a WPF window: the same cards, the same tabs in the same order, the same
/// refresh rhythm and the same rules for what may be changed while the server runs. This file is the shell:
/// startup, the refresh of the whole picture, and starting and stopping the server and the clients. Each tab
/// lives in its own partial file.
/// </summary>
public partial class MainWindow : Window
{
    private static string DisplayVersion => OfflineDaoc.Launcher.AppVersion.Current;
    private const int AutoRefreshMilliseconds = 5 * 60 * 1000;
    private const int RvrSnapshotRefreshMilliseconds = 30 * 1000;
    private const int ServerReadinessPollMilliseconds = 500;

    private const int TabPopulation = 0, TabGroups = 1, TabRvr = 2, TabBattlegrounds = 3, TabEvents = 4,
        TabRecords = 5, TabOptions = 6, TabGoals = 7, TabExchange = 8, TabLog = 9;

    private readonly Install _install;
    private readonly ServerControl _server;
    private readonly SnapshotReader _reader;
    private readonly ServerSettings _settings;
    private readonly RosterAdmin _roster;
    private readonly ClientLauncher _client;

    private readonly List<BotRow> _bots = [];
    private readonly List<GroupRow> _groups = [];
    private RvrWorldSnapshot? _rvrWorld;
    private bool _rvrServerRunning;

    private readonly DispatcherTimer _displayClock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _autoRefresh = new() { Interval = TimeSpan.FromMilliseconds(AutoRefreshMilliseconds) };
    private readonly DispatcherTimer _serverReadinessPoll = new() { Interval = TimeSpan.FromMilliseconds(ServerReadinessPollMilliseconds) };
    private DateTime _nextAutoRefreshUtc;
    private DateTime _nextRvrSnapshotRefreshUtc;

    private bool _refreshing;
    private bool _generatingBot;
    private bool _resettingKeepsRelics;
    private string? _delayTip;

    internal MainWindow(Install install, string[] args)
    {
        _install = install;
        _server = new ServerControl(install);
        _reader = new SnapshotReader(install, _server);
        _settings = new ServerSettings(install, _server);
        _roster = new RosterAdmin(install, _server);
        _client = new ClientLauncher(install);

        InitializeComponent();
        Title = "OFFLINE DAoC - CROWN";
        VersionText.Text = VersionLabel();

        SetUpPopulation();
        SetUpGroups();
        SetUpRvr();
        SetUpEvents();
        SetUpRecords();
        SetUpOptions();
        SetUpGoals();
        SetUpExchange();
        SetUpLog();

        StartButton.Click += (_, _) => StartServer();
        StopButton.Click += async (_, _) => await StopServerAsync();
        PlayButton.Click += (_, _) => LaunchClient();
        RefreshButton.Click += async (_, _) => await RefreshDashboardAsync();
        DeleteAllButton.Click += async (_, _) => await DeleteAllBotsAsync();
        ResetKeepsButton.Click += async (_, _) => await ResetKeepsRelicsAsync();

        _server.Exited += () => Dispatcher.InvokeAsync(async () =>
        {
            _serverReadinessPoll.Stop();
            await RefreshDashboardAsync();
        });

        _displayClock.Tick += (_, _) => OnDisplayClock();
        _autoRefresh.Tick += async (_, _) =>
        {
            ScheduleNextAutoRefresh();
            await RefreshDashboardAsync();
        };
        _serverReadinessPoll.Tick += async (_, _) => await RefreshWhenServerReadyAsync();
        Tabs.SelectionChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, Tabs)) return;
            OnTabChanged();
        };

        foreach (string argument in args)
        {
            int index = argument.ToLowerInvariant() switch
            {
                "--tab=population" => TabPopulation,
                "--tab=groups" => TabGroups,
                "--tab=rvr" => TabRvr,
                "--tab=battlegrounds" or "--tab=frontiers" => TabBattlegrounds,
                "--tab=events" => TabEvents,
                "--tab=records" => TabRecords,
                "--tab=options" => TabOptions,
                "--tab=goals" => TabGoals,
                "--tab=exchange" => TabExchange,
                "--tab=log" => TabLog,
                _ => -1,
            };
            if (index >= 0) Tabs.SelectedIndex = index;
        }

        ContentRendered += async (_, _) =>
        {
            await RefreshDashboardAsync();
            await RefreshRealmExchangeAsync();
            _displayClock.Start();
            ScheduleNextAutoRefresh();
            UpdateAutoRefreshCountdown();
            _autoRefresh.Start();
            OnTabChanged();
        };
        Closing += (_, _) =>
        {
            _serverReadinessPoll.Stop();
            _displayClock.Stop();
            _autoRefresh.Stop();
            _logTimer.Stop();
            _goalsPoll.Stop();
            _server.Dispose();
        };
    }

    private Brush Res(string key) => (Brush)FindResource(key);

    /// <summary>
    /// Replaces a table's rows and keeps the sort the person chose by clicking a column heading: assigning a new
    /// ItemsSource drops the sort, so every refresh used to bring the default order back.
    /// </summary>
    internal static void SetGridItems(DataGrid grid, System.Collections.IEnumerable? items)
    {
        var sorts = grid.Items.SortDescriptions.ToList();
        var directions = grid.Columns.Select(column => (column, column.SortDirection)).ToList();
        grid.ItemsSource = items;
        if (sorts.Count == 0) return;
        grid.Items.SortDescriptions.Clear();
        foreach (System.ComponentModel.SortDescription sort in sorts)
            grid.Items.SortDescriptions.Add(sort);
        foreach (var (column, direction) in directions)
            column.SortDirection = direction;
    }

    private void SetFooter(string text) => FooterText.Text = text;

    internal static string VersionLabel() => $"VERSION {DisplayVersion}";

    // Mirrors the server's classes/enable_sluaghbinder property; a missing row means enabled (the "b" edition default).
    /* ---------------- refresh ---------------- */

    private void ScheduleNextAutoRefresh() => _nextAutoRefreshUtc = DateTime.UtcNow.AddMilliseconds(AutoRefreshMilliseconds);

    private void UpdateAutoRefreshCountdown()
    {
        TimeSpan remaining = _nextAutoRefreshUtc == default
            ? TimeSpan.FromMilliseconds(AutoRefreshMilliseconds)
            : _nextAutoRefreshUtc - DateTime.UtcNow;
        string text = Text.FormatAutoRefreshRemaining(remaining);
        if (CountdownText.Text != text) CountdownText.Text = text;
    }

    /// <summary>Once a second: repaint the clocks from the last snapshot. No database reads, no server writes.</summary>
    private void OnDisplayClock()
    {
        UpdateAutoRefreshCountdown();
        RefreshRvrSnapshotIfDue();
        TickVisibleClocks();
    }

    private void RefreshRvrSnapshotIfDue()
    {
        DateTime nowUtc = DateTime.UtcNow;
        if (_refreshing || nowUtc < _nextRvrSnapshotRefreshUtc)
            return;
        _nextRvrSnapshotRefreshUtc = nowUtc.AddMilliseconds(RvrSnapshotRefreshMilliseconds);
        RvrWorldSnapshot? latest = _reader.ReadRvrWorld();
        if (latest == null || _rvrWorld != null && latest.UpdatedUtc <= _rvrWorld.UpdatedUtc)
            return;
        _rvrWorld = latest;
        RenderActiveRvr();
    }

    private async Task RefreshDashboardAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        RefreshButton.Content = "READING…";
        SetFooter("Reading current playerbot status…");
        try
        {
            DashboardSnapshot snapshot = await Task.Run(_reader.ReadDashboard);
            _bots.Clear();
            _bots.AddRange(snapshot.Bots);
            _groups.Clear();
            _groups.AddRange(snapshot.Groups);
            _rvrWorld = snapshot.RvrWorld;
            _rvrServerRunning = snapshot.ServerState.Equals("Running", StringComparison.OrdinalIgnoreCase);
            ShowBattlegrounds(_rvrWorld?.Battlegrounds, _rvrServerRunning);
            ShowKeeps(snapshot.Keeps);
            ShowLeaders(snapshot.Leaders);

            bool snapshotStarting = snapshot.ServerState.Equals("Starting", StringComparison.OrdinalIgnoreCase);
            string displayedState = _server.Stopping ? "Stopping…" : snapshotStarting ? "Starting…" : snapshot.ServerState;
            ServerStateText.Text = displayedState.ToUpperInvariant();
            ServerStateText.Foreground = _server.Stopping ? Res("Bad")
                : snapshotStarting ? Res("Gold")
                : _rvrServerRunning ? Res("Ok") : Res("Muted");
            OnlineText.Text = snapshot.Bots.Count(bot => bot.IsOnline).ToString("N0");
            AlbionText.Text = RealmRosterValue(snapshot.Bots, "Albion");
            MidgardText.Text = RealmRosterValue(snapshot.Bots, "Midgard");
            HiberniaText.Text = RealmRosterValue(snapshot.Bots, "Hibernia");
            DelayText.Text = snapshot.BotAiDelay is { } aiDelay ? $"{aiDelay.AverageMs:0.0} ms" : "—";
            string delayTip = snapshot.BotAiDelay is { } aiPeak
                ? $"{PerformanceHelp}{Environment.NewLine}Last minute: average {aiPeak.AverageMs:0.0} ms, slowest {aiPeak.PeakMs:N0} ms over {aiPeak.Samples:N0} ticks."
                : $"{PerformanceHelp}{Environment.NewLine}Shown about a minute after the server starts.";
            if (delayTip != _delayTip)
            {
                _delayTip = delayTip;
                DelayText.ToolTip = delayTip;
            }

            StartButton.IsEnabled = !_resettingKeepsRelics && !_savingOptions && !_server.Stopping &&
                                    snapshot.ServerState == "Stopped" && File.Exists(_install.ServerExecutable);
            ResetKeepsButton.IsEnabled = !_resettingKeepsRelics && !_savingOptions && snapshot.ServerState == "Stopped" && _server.IsFullyStopped();
            StopButton.IsEnabled = !_server.Stopping && snapshot.ServerState is "Running" or "Starting";
            PlayButton.IsEnabled = !_server.Stopping && snapshot.ServerState == "Running" && _client.ClassicAvailable;

            UpdateOptionControls(snapshot);
            ApplyFilter();
            UpdateDeleteButtons();
            RenderActiveGroups();
            RenderActiveRvr();
            await RefreshLogAsync();
            SetFooter($"Realm Exchange {_auctions.Count:N0} listings • Memory {snapshot.ServerMemoryMb:0} MB • Bot status updated {DateTime.Now:T}");
            UpdateAutoRefreshCountdown();
        }
        catch (Exception exception)
        {
            SetFooter($"Dashboard refresh failed: {exception.Message}");
        }
        finally
        {
            _refreshing = false;
            RefreshButton.Content = "REFRESH";
        }
    }

    private const string PerformanceHelp = "Average time the server spends on bot and monster AI each game tick, over the last minute. Lower is better. ms means milliseconds; 1,000 ms equals one second.";

    private static string RealmRosterValue(IReadOnlyCollection<BotRow> bots, string realm)
    {
        int total = bots.Count(bot => bot.Realm == realm && !bot.DeletionQueued);
        int online = bots.Count(bot => bot.Realm == realm && bot.IsOnline && !bot.DeletionQueued);
        return $"{total:N0} ROSTER\n{online:N0} ONLINE";
    }

    private void OnTabChanged()
    {
        switch (Tabs.SelectedIndex)
        {
            case TabRecords:
                _ = RefreshRecordsAsync();
                break;
            case TabGoals:
                UpdateGoalsState();
                break;
            case TabLog:
                _ = RefreshLogAsync();
                break;
        }

        _logTimer.IsEnabled = Tabs.SelectedIndex == TabLog;
    }

    /// <summary>Repaints the task and meet-up clocks of what is on screen, and nothing else.</summary>
    private void TickVisibleClocks()
    {
        switch (Tabs.SelectedIndex)
        {
            case TabPopulation:
                foreach (BotRow bot in _shownBots) bot.TickClocks();
                break;
            case TabRvr:
                foreach (BotRow bot in _shownRvr) bot.TickClocks();
                break;
            case TabGroups:
                TickGroupClocks();
                break;
            case TabEvents:
                foreach (EventView view in _shownEvents) view.TickClock();
                break;
        }
    }

    /* ---------------- the server ---------------- */

    private void StartServer()
    {
        // The exact-process check closes the small window between Process.Start and the TCP listener coming
        // online. Without it, a second click can start another CoreServer while the first one is still loading
        // the world, and both then contend for the same SQLite database.
        if (_resettingKeepsRelics || _savingOptions || _server.OwnsRunningServer || _server.IsRunningOrPresent()) return;
        if (GoalsHaveUnsavedChanges)
        {
            MessageBox.Show(this, "Save or undo your edits in Bot Goals Setting before starting the server.", "Unsaved bot goals");
            return;
        }

        try { OfflineDaoc.Configuration.BotGoalSettings.Load(Path.Combine(_install.ServerDirectory, OfflineDaoc.Configuration.BotGoalSettings.FileName)); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Correct Bot Goals Setting before starting:\n" + ex.Message, "Invalid bot goals");
            return;
        }

        if (!File.Exists(_install.ServerExecutable))
        {
            MessageBox.Show(this, "The compiled server package is missing.", "Cannot start", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        double availableGb = AvailableMemoryBytes() / 1024d / 1024d / 1024d;
        if (availableGb < 4 && MessageBox.Show(this,
                $"Only {availableGb:F1} GB of memory is currently available. Close some programs before running a large bot population. Start anyway?",
                "Low available memory", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        StartButton.IsEnabled = false;
        try
        {
            _server.Start();
            ShowStartingState();
            _serverReadinessPoll.Stop();
            _serverReadinessPoll.Start();
        }
        catch (Exception exception)
        {
            _serverReadinessPoll.Stop();
            StartButton.IsEnabled = true;
            MessageBox.Show(this, exception.Message, "Unable to start server", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _ = RefreshDashboardAsync();
        }
    }

    private void ShowStartingState()
    {
        ServerStateText.Text = "STARTING…";
        ServerStateText.Foreground = Res("Gold");
        StartButton.IsEnabled = false;
        StopButton.IsEnabled = false;
        PlayButton.IsEnabled = false;
        SetFooter("Server is starting — Enter Realm will unlock automatically when it is ready…");
    }

    private async Task StopServerAsync()
    {
        _serverReadinessPoll.Stop();
        try
        {
            // A server this program started needs no question: show the stop at once. For any other server the
            // stopping state appears only after the person has agreed to force-close it.
            if (_server.OwnsRunningServer)
                ShowStoppingState();
            StopOutcome outcome = await _server.StopAsync(() =>
            {
                bool agreed = MessageBox.Show(this,
                    "This server was started by another program (probably the launcher), so the dashboard cannot ask it to exit cleanly.\n\n" +
                    "Force-closing it can lose whatever the world has not saved yet (up to the last few minutes of progress). " +
                    "To stop it safely, press STOP SERVER in the program that started it.\n\n" +
                    "Force-close this exact local CoreServer process anyway?",
                    "Stop server", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
                if (agreed) ShowStoppingState();
                return agreed;
            });
            switch (outcome)
            {
                case StopOutcome.StillShuttingDown:
                    MessageBox.Show(this, "The server is still shutting down. It has not been force-closed.", "Shutdown pending",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    break;
                case StopOutcome.StillRunning:
                    MessageBox.Show(this, "The server process has not exited yet.", "Shutdown pending",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    break;
            }
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Unable to stop server", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            await RefreshDashboardAsync();
        }
    }

    private void ShowStoppingState()
    {
        ServerStateText.Text = "STOPPING…";
        ServerStateText.Foreground = Res("Bad");
        StartButton.IsEnabled = false;
        StopButton.IsEnabled = false;
        PlayButton.IsEnabled = false;
        SetFooter("Server is shutting down safely…");
    }

    private async Task RefreshWhenServerReadyAsync()
    {
        bool serverReady = _server.IsListening();
        if (!serverReady && _server.OwnsRunningServer)
            return;

        // Do not stop the probe while another refresh owns the snapshot gate.
        // Its next lightweight tick will perform the one readiness refresh.
        if (_refreshing)
            return;

        await RefreshDashboardAsync();
        // A short SQLite startup lock may make the first snapshot fail. Keep probing until the successful
        // refresh actually enables Enter Realm.
        if (!_server.OwnsRunningServer || PlayButton.IsEnabled)
            _serverReadinessPoll.Stop();
    }

    /* ---------------- the clients ---------------- */

    private void LaunchClient()
    {
        if (!_server.IsListening())
        {
            MessageBox.Show(this, "Start the local server first.", "Server stopped", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            _client.LaunchClassic();
        }
        catch (FileNotFoundException exception)
        {
            MessageBox.Show(this, exception.Message, "Client not ready", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Unable to start the client",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /* ---------------- keeps and relics ---------------- */

    private async Task ResetKeepsRelicsAsync()
    {
        if (_resettingKeepsRelics || !_server.IsFullyStopped())
        {
            MessageBox.Show(this, "Stop the server completely before resetting keeps and relics.", "Server must be stopped");
            return;
        }

        if (MessageBox.Show(this,
                "Return all keeps to their original realms, clear keep guild claims, and return all six relics to their home shrines?\n\nCharacters, bots, inventories, coins, Realm Exchange and event records are not changed. A small backup of the keep/relic rows will be saved.",
                "Reset Keeps & Relics", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        _resettingKeepsRelics = true;
        ResetKeepsButton.IsEnabled = StartButton.IsEnabled = false;
        try
        {
            var result = await Task.Run(() => KeepRelicReset.Apply(_install.Database,
                Path.Combine(_install.Runtime, "data", "keep-relic-reset-backups"), _server.IsFullyStopped));
            _reader.NoteKeepRelicReset(result.UpdatedUtc);
            _rvrWorld = null; // Never display old ownership or rally attendance after a reset.
            MessageBox.Show(this,
                $"Reset complete: {result.Keeps} keeps and {result.Relics} relics.\n\nStart the server to load the restored ownership and refresh Realm Events.\n\nBackup: {result.Backup}",
                "Keeps & relics restored");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Reset failed — no partial reset", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _resettingKeepsRelics = false;
            await RefreshDashboardAsync();
        }
    }

    /* ---------------- low memory check ---------------- */

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    private static ulong AvailableMemoryBytes()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? status.AvailablePhysical : 0;
    }
}
