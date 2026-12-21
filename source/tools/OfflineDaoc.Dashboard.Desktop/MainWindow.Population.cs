using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OfflineDaoc.BotChat;
using OfflineDaoc.Launcher;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>The "Active Population" tab and the roster administration around it (create, delete, teleport).</summary>
public partial class MainWindow
{
    private List<BotRow> _shownBots = [];
    private string? _populationBand;
    private bool _syncingPopulationBand;
    private PopulationManager? _populationManager;
    private PopulationSettings _populationSettings = new();
    private TextBox? _autoTarget, _autoCap36To49, _autoCap50, _autoTotal, _autoMinutes, _autoBatch, _autoCapMinutes, _autoMaxParked;
    private CheckBox? _autoEnabled;
    private Button? _autoSave;
    private TextBlock? _autoStatus;
    private TextBlock? _autoSummary;
    private sealed record BotClassChoice(int? Realm, int? ClassId, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    private void SetUpPopulation()
    {
        RealmFilter.ItemsSource = new[] { "All realms", "Albion", "Midgard", "Hibernia" };
        RealmFilter.SelectedIndex = 0;
        RealmFilter.SelectionChanged += (_, _) => ApplyFilter();
        SearchBox.TextChanged += (_, _) => ApplyFilter();
        OnlineOnlyCheck.Click += (_, _) => ApplyFilter();
        ParkedOnlyCheck.Click += (_, _) => ApplyFilter();
        PopulationBreakdownGrid.SelectionChanged += (_, _) => OnPopulationBandSelected();
        DeleteBotButton.Click += async (_, _) => await DeleteSelectedBotAsync();
        ChatStyleBox.ItemsSource = BotChatStyle.All;
        ChatStyleBox.SelectedItem = BotChatStyle.Veteran;
        SetChatStyleButton.Click += async (_, _) => await SetChatStyleSelectedAsync();
        BotGrid.SelectionChanged += (_, _) => UpdateDeleteButtons();

        BotBatchClass.ItemsSource = new[] { new BotClassChoice(null, null, "Any class") }
            .Concat(BotCharacterGenerator.AllClasses().Select(choice =>
                new BotClassChoice(choice.Realm, choice.ClassId, $"{RealmName(choice.Realm)} - {choice.ClassName}")))
            .ToList();
        BotBatchClass.SelectedIndex = 0;
        BotBatchCount.Text = "1";
        DeleteMatchingBotsButton.Click += async (_, _) => await DeleteMatchingBotsAsync();
        AddBotsButton.Click += async (_, _) => await AddBotsAsync();

        TeleportItem.Click += async (_, _) => await TeleportToSelectedBotAsync();
        // A right click has to select the row first, or the menu acts on whatever was selected before.
        BotGrid.PreviewMouseRightButtonDown += (_, e) =>
        {
            DataGridRow? row = FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject);
            if (row != null)
            {
                BotGrid.SelectedItem = row.Item;
                row.IsSelected = true;
            }
        };
        BotGrid.ContextMenuOpening += (_, e) =>
        {
            BotRow? bot = SelectedBot();
            bool canTeleport = bot is { BotId: not null, IsOnline: true, DeletionQueued: false } && _server.IsListening();
            TeleportItem.IsEnabled = canTeleport;
            TeleportItem.ToolTip = canTeleport ? $"Teleport your logged-in character to {bot!.Name}." : "The server and selected playerbot must both be online.";
            if (bot == null) e.Handled = true;
        };

        Wire(GrowAlbion1, 1, "Albion", 1);
        Wire(GrowAlbion50, 1, "Albion", 50);
        Wire(GrowMidgard1, 2, "Midgard", 1);
        Wire(GrowMidgard50, 2, "Midgard", 50);
        Wire(GrowHibernia1, 3, "Hibernia", 1);
        Wire(GrowHibernia50, 3, "Hibernia", 50);
        SetUpPopulationSettings();
    }

    private static T? FindAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element != null)
        {
            if (element is T match) return match;
            element = VisualTreeHelper.GetParent(element);
        }

        return null;
    }

    private BotRow? SelectedBot() => BotGrid.SelectedItem as BotRow;

    private void ApplyFilter()
    {
        if (BotGrid == null) return;
        string realm = RealmFilter.SelectedItem?.ToString() ?? "All realms";
        string search = SearchBox.Text.Trim();
        bool onlineOnly = OnlineOnlyCheck.IsChecked == true;
        bool parkedOnly = ParkedOnlyCheck.IsChecked == true;
        long? selectedId = SelectedBot()?.BotId;
        string? selectedName = SelectedBot()?.Name;

        UpdatePopulationBreakdown(realm);

        _shownBots = _bots
            .Where(bot => (!onlineOnly || bot.IsOnline) &&
                          (!parkedOnly || bot.IsParked) &&
                          (realm == "All realms" || bot.Realm == realm) &&
                          (_populationBand == null || PopulationBreakdown.BandOf(bot.Level) == _populationBand) &&
                          (search.Length == 0 ||
                           $"{bot.Name} {bot.Realm} {bot.RaceName} {bot.Gender} {bot.ClassName} {bot.ZoneName} {bot.Activity}"
                               .Contains(search, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(bot => bot.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        SetGridItems(BotGrid, _shownBots);
        BotRow? again = _shownBots.FirstOrDefault(bot => selectedId != null ? bot.BotId == selectedId : bot.Name == selectedName);
        if (again != null && selectedName != null) BotGrid.SelectedItem = again;
    }

    private void OnPopulationBandSelected()
    {
        if (_syncingPopulationBand)
            return;

        string? band = (PopulationBreakdownGrid.SelectedItem as PopulationBreakdownRow)?.Band;
        if (string.Equals(band, "TOTAL", StringComparison.Ordinal))
            band = null;
        if (string.Equals(band, _populationBand, StringComparison.Ordinal))
            return;

        _populationBand = band;
        ApplyFilter();
    }

    private void UpdatePopulationBreakdown(string realm)
    {
        if (PopulationBreakdownGrid == null) return;
        IEnumerable<BotRow> bots = realm == "All realms" ? _bots : _bots.Where(bot => bot.Realm == realm);
        List<PopulationBreakdownRow> rows = PopulationBreakdown.Build(bots.Select(bot =>
            new PopulationBot(bot.Level, bot.ObjectiveKind, bot.IsOnline, bot.IsParked, bot.DeletionQueued))).ToList();

        _syncingPopulationBand = true;
        try
        {
            SetGridItems(PopulationBreakdownGrid, rows);
            PopulationBreakdownRow? selected = _populationBand == null
                ? rows.FirstOrDefault(row => row.IsTotal)
                : rows.FirstOrDefault(row => !row.IsTotal && row.Band == _populationBand);
            if (selected == null && _populationBand != null)
            {
                _populationBand = null;
                selected = rows.FirstOrDefault(row => row.IsTotal);
            }
            PopulationBreakdownGrid.SelectedItem = selected;
        }
        finally
        {
            _syncingPopulationBand = false;
        }

        if (PopulationBreakdownSummary != null)
        {
            string band = _populationBand == null ? string.Empty : $"  ·  BAND {_populationBand}";
            PopulationBreakdownSummary.Text = $"POPULATION BY BAND AND GOAL  ·  {realm.ToUpperInvariant()}{band}";
        }
    }

    private void UpdateDeleteButtons()
    {
        bool serverRunning = _server.IsRunningOrPresent();
        DeleteBotButton.IsEnabled = SelectedBot() is { CanDelete: true } selected && (!selected.DeletionQueued || !serverRunning);
        DeleteAllButton.IsEnabled = _bots.Any(bot => bot.BotId.HasValue && (!bot.DeletionQueued || !serverRunning));
    }

    /* ---------------- create ---------------- */

    private void Wire(Button button, int realm, string realmName, int level)
    {
        button.ToolTip = $"Create 8 level {level} {realmName} characters. Hold Shift or Control for 80.";
        button.Click += async (_, _) => await GenerateAsync(realm, realmName, level);
    }

    // A click makes eight bots at a time, a full party (owner 2026-11-18; five before), and Shift or Control eighty.
    private static int GenerationBatchSize() =>
        Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 80 : 8;

    private void SetRealmGenerationEnabled(bool enabled)
    {
        foreach (Button button in new[] { GrowAlbion1, GrowAlbion50, GrowMidgard1, GrowMidgard50, GrowHibernia1, GrowHibernia50 })
            button.IsEnabled = enabled;
        AddBotsButton.IsEnabled = enabled;
    }

    private async Task GenerateAsync(int realm, string realmName, int level)
    {
        if (_generatingBot) return;

        int batchSize = GenerationBatchSize();
        _generatingBot = true;
        SetRealmGenerationEnabled(false);
        SetFooter(batchSize == 1
            ? $"Rolling a new level {level} {realmName} character…"
            : $"Creating {batchSize} level {level} {realmName} characters plus the stealth needed for the realm's 3% quota…");
        try
        {
            IReadOnlyList<BotCharacterGenerator.Identity> identities =
                await Task.Run(() => _roster.Generate(realm, batchSize, level));
            RealmFilter.SelectedItem = realmName;
            await RefreshDashboardAsync();
            BotCharacterGenerator.Identity last = identities[^1];
            int stealthAdded = identities.Count(identity => BotCharacterGenerator.IsStealthClass(identity.ClassId));
            SelectBot(last.Name);
            SetFooter(batchSize == 1
                ? $"Created {last.Name}, a level {level} {last.RaceName} {last.ClassName}. Queued for staggered login."
                : $"Created {identities.Count} level {level} {realmName} characters ({batchSize} requested, {stealthAdded} stealth for the realm's 3% quota). All are queued for staggered login.");
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Unable to generate bot", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _generatingBot = false;
            SetRealmGenerationEnabled(true);
        }
    }

    private async Task SetChatStyleSelectedAsync()
    {
        string style = ChatStyleBox.SelectedItem as string ?? BotChatStyle.Veteran;
        long[] ids = BotGrid.SelectedItems.OfType<BotRow>()
            .Where(bot => bot.BotId.HasValue)
            .Select(bot => bot.BotId!.Value)
            .Distinct()
            .ToArray();
        if (ids.Length == 0)
        {
            SetFooter("Select at least one roster bot (Ctrl-click for several) before setting its chat style.");
            return;
        }

        try
        {
            int changed = await Task.Run(() => _roster.SetChatStyles(ids, style, _server.IsRunningOrPresent()));
            await RefreshDashboardAsync();
            SetFooter($"Chat style '{style}' set for {changed} bot(s)." +
                (_server.IsRunningOrPresent() ? " The running server will apply it to live bots too." : string.Empty));
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Unable to set chat style", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SelectBot(string name)
    {
        BotRow? match = _shownBots.FirstOrDefault(bot => bot.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (match == null) return;
        BotGrid.SelectedItem = match;
        BotGrid.ScrollIntoView(match);
    }

    /* ---------------- delete and teleport ---------------- */

    private async Task DeleteSelectedBotAsync()
    {
        BotRow? bot = SelectedBot();
        bool serverRunning = _server.IsRunningOrPresent();
        if (bot?.CanDelete != true || bot.BotId is null || bot.DeletionQueued && serverRunning)
            return;

        string warning = $"Permanently delete {bot.Name}, the level {bot.Level} {bot.RaceName} {bot.ClassName}?\n\n" +
                         "This removes the character, equipment, backpack, bank contents, coins, and Realm Exchange listings. This cannot be undone.";
        if (MessageBox.Show(this, warning, "Delete bot character forever", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        try
        {
            long id = bot.BotId.Value;
            bool queued = await Task.Run(() => _roster.DeleteBot(id));
            await RefreshDashboardAsync();
            MessageBox.Show(this,
                queued
                    ? $"{bot.Name} was marked for deletion. The server will boot the live bot first, then permanently remove its character data."
                    : $"{bot.Name} and all owned character data were permanently deleted.",
                queued ? "Deletion queued" : "Character deleted", MessageBoxButton.OK,
                queued ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Unable to delete character", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task DeleteAllBotsAsync()
    {
        bool serverRunning = _server.IsRunningOrPresent();
        int count = _bots.Count(bot => bot.BotId.HasValue && (!bot.DeletionQueued || !serverRunning));
        if (count <= 0)
            return;

        string warning = $"Are you sure you want to permanently delete all {count:N0} bot characters?\n\n" +
                         "This removes every bot's character progress, equipment, backpack, bank contents, coins, and associated Realm Exchange records, " +
                         "and the guilds the bots founded (their keeps are released). " +
                         "Your player account, player characters and player guilds are not affected. This cannot be undone.";
        if (MessageBox.Show(this, warning, "Delete every bot forever?", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        try
        {
            bool queued = await Task.Run(() => _roster.DeleteAllBots());
            await RefreshDashboardAsync();
            MessageBox.Show(this,
                queued
                    ? "All bot characters were marked for permanent deletion. The running server will remove each live world actor before deleting its saved data."
                    : "All bot characters and all of their owned data were permanently deleted.",
                queued ? "Delete-all queued" : "All bots deleted", MessageBoxButton.OK,
                queued ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Unable to delete all bots", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string RealmName(int realm) => realm switch
    {
        1 => "Albion",
        2 => "Midgard",
        3 => "Hibernia",
        _ => "Unknown",
    };

    private BotClassChoice? SelectedBatchClass() => BotBatchClass.SelectedItem as BotClassChoice;

    private bool TryReadBatchLevel(bool required, out int? level, out string error)
    {
        level = null;
        error = null;
        string text = BotBatchLevel.Text.Trim();
        if (text.Length == 0)
        {
            if (required) error = "Enter a level between 1 and 50.";
            return !required;
        }

        if (!int.TryParse(text, out int value) || value is < 1 or > 50)
        {
            error = "Enter a level between 1 and 50.";
            return false;
        }

        level = value;
        return true;
    }

    private bool TryReadBatchCount(out int count, out string error)
    {
        count = 0;
        error = null;
        if (!int.TryParse(BotBatchCount.Text.Trim(), out count) || count is < 1 or > 80)
        {
            error = "Enter a number between 1 and 80.";
            return false;
        }

        return true;
    }

    private static string DescribeBatchFilter(int? level, BotClassChoice? choice)
    {
        string levelText = level.HasValue ? $"level {level.Value}" : "any level";
        string classText = choice?.ClassId.HasValue == true ? choice.DisplayName : "any class";
        return $"{levelText}, {classText}";
    }

    private async Task DeleteMatchingBotsAsync()
    {
        BotClassChoice? choice = SelectedBatchClass();
        if (!TryReadBatchLevel(required: false, out int? level, out string error))
        {
            MessageBox.Show(this, error, "Invalid level", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (level == null && choice?.ClassId == null)
        {
            MessageBox.Show(this, "Choose a level, a class, or both.", "No filter",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        int count;
        try
        {
            count = await Task.Run(() => _roster.CountMatchingBots(level, choice?.ClassId));
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Unable to count bots", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (count <= 0)
        {
            MessageBox.Show(this, "No bot matches the selected level and class.", "No matching bots",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string filter = DescribeBatchFilter(level, choice);
        string warning = $"Are you sure you want to permanently delete {count:N0} bot characters matching {filter}?\n\n" +
                         "This removes their character progress, equipment, backpack, bank contents, coins, and associated Realm Exchange records, " +
                         "and the guilds they founded (their keeps are released). " +
                         "Your player account, player characters and player guilds are not affected. This cannot be undone.";
        if (MessageBox.Show(this, warning, "Delete matching bots forever?", MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        try
        {
            (int deleted, bool queued) = await Task.Run(() => _roster.DeleteMatchingBots(level, choice?.ClassId));
            await RefreshDashboardAsync();
            MessageBox.Show(this,
                queued
                    ? $"{deleted:N0} bot characters were marked for permanent deletion. The running server will remove each live world actor before deleting its saved data."
                    : $"{deleted:N0} bot characters and all of their owned data were permanently deleted.",
                queued ? "Delete queued" : "Bots deleted", MessageBoxButton.OK,
                queued ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Unable to delete matching bots", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task AddBotsAsync()
    {
        if (_generatingBot) return;
        BotClassChoice? choice = SelectedBatchClass();
        if (choice == null || choice.Realm is not int realm || choice.ClassId is not int classId)
        {
            MessageBox.Show(this, "Choose a specific class, not 'Any class'.", "Class needed",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!TryReadBatchLevel(required: true, out int? level, out string error) || level == null)
        {
            MessageBox.Show(this, error, "Invalid level", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!TryReadBatchCount(out int count, out error))
        {
            MessageBox.Show(this, error, "Invalid count", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _generatingBot = true;
        SetRealmGenerationEnabled(false);
        SetFooter($"Creating {count} level {level.Value} {choice.DisplayName} characters…");
        try
        {
            IReadOnlyList<BotCharacterGenerator.Identity> identities =
                await Task.Run(() => _roster.GenerateSpecific(realm, classId, level.Value, count));
            RealmFilter.SelectedItem = RealmName(realm);
            await RefreshDashboardAsync();
            SelectBot(identities[^1].Name);
            SetFooter($"Created {identities.Count} level {level.Value} {choice.DisplayName} characters. Queued for staggered login.");
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Unable to add bots", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _generatingBot = false;
            SetRealmGenerationEnabled(true);
        }
    }

    private async Task TeleportToSelectedBotAsync()
    {
        BotRow? bot = SelectedBot();
        if (bot is not { BotId: not null, IsOnline: true, DeletionQueued: false } || !_server.IsListening())
        {
            MessageBox.Show(this, "The server and selected playerbot must both be online.", "Teleport unavailable",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            string account = PortableCredentials.ReadOrCreate(_install.Runtime).Account;
            long id = bot.BotId.Value;
            await Task.Run(() => _roster.QueueTeleport(id, account));
            SetFooter($"Teleport requested — your logged-in character will move to {bot.Name}.");
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Unable to teleport", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SetUpPopulationSettings()
    {
        _populationSettings = PopulationSettings.Load(_install.Database);
        PopulationAutoHost.Children.Clear();

        var heading = new TextBlock
        {
            Text = "AUTO POPULATION",
            Style = (Style)FindResource("CardCaption"),
            Margin = new Thickness(0, 0, 0, 2),
        };
        var description = new TextBlock
        {
            Text = "Creates level-1 bots in the 1–14 band (classes over the whole realm) and lets the server load them without a restart. The target counts normal bots; the 3% stealth quota is additional. Caps count every bot that is not parked, including those still logging in. At each creation cycle the parked bots beyond the maximum per realm and band are deleted, the lowest levels first. Parameters are saved only while the server is stopped.",
            Style = (Style)FindResource("MutedText"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
        };
        var fields = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        _autoTarget = AddAutoSetting(fields, "Target normal 1–14", _populationSettings.TargetPerRealm);
        _autoCap36To49 = AddAutoSetting(fields, "Cap 36–49 / realm", _populationSettings.Cap36To49);
        _autoCap50 = AddAutoSetting(fields, "Cap 50 / realm", _populationSettings.Cap50);
        _autoTotal = AddAutoSetting(fields, "Total DB cap", _populationSettings.TotalCap);
        _autoMinutes = AddAutoSetting(fields, "Creation every (min)", _populationSettings.CreationMinutes);
        _autoBatch = AddAutoSetting(fields, "Batch / realm", _populationSettings.CreationBatch);
        _autoCapMinutes = AddAutoSetting(fields, "Cap check (min)", _populationSettings.CapMinutes);
        _autoMaxParked = AddAutoSetting(fields, "Max parked / realm / band", _populationSettings.MaxParkedPerBand);

        _autoEnabled = new CheckBox
        {
            Content = "ENABLED",
            IsChecked = _populationSettings.Enabled,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("Gold2"),
        };
        _autoSave = new Button
        {
            Content = "SAVE AUTO POPULATION",
            Style = (Style)FindResource("GoldButton"),
            Padding = new Thickness(14, 4, 14, 4),
        };
        _autoSave.Click += (_, _) => SavePopulationSettings();
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        controls.Children.Add(_autoEnabled);
        controls.Children.Add(_autoSave);
        _autoStatus = new TextBlock
        {
            Text = "Dashboard creates level-1 bots; the server picks them up without restart.",
            Style = (Style)FindResource("MutedText"),
            TextWrapping = TextWrapping.Wrap,
        };
        var capsCaption = new TextBlock
        {
            Text = "CAPS PER REALM / BAND",
            Style = (Style)FindResource("CardCaption"),
            Margin = new Thickness(0, 4, 0, 2),
        };
        _autoSummary = new TextBlock
        {
            Text = "Waiting for the first roster refresh.",
            Style = (Style)FindResource("MutedText"),
            TextWrapping = TextWrapping.Wrap,
        };
        PopulationAutoHost.Children.Add(heading);
        PopulationAutoHost.Children.Add(description);
        PopulationAutoHost.Children.Add(fields);
        PopulationAutoHost.Children.Add(controls);
        PopulationAutoHost.Children.Add(_autoStatus);
        PopulationAutoHost.Children.Add(capsCaption);
        PopulationAutoHost.Children.Add(_autoSummary);

        _populationManager = new PopulationManager(_install, _roster, _populationSettings,
            () => _server.IsListening(), ReportPopulation, ReportPopulationCreated);
        _populationManager.Start();
        UpdatePopulationSettingsState();
        UpdatePopulationSummary();
    }

    private TextBox AddAutoSetting(WrapPanel panel, string label, int value)
    {
        var field = new StackPanel { Width = 125, Margin = new Thickness(0, 0, 10, 4) };
        field.Children.Add(new TextBlock
        {
            Text = label,
            Style = (Style)FindResource("MutedText"),
            Margin = new Thickness(0, 0, 0, 2),
        });
        var box = new TextBox
        {
            Text = value.ToString(),
            Style = (Style)FindResource("SearchBox"),
            Width = 110,
            HorizontalAlignment = HorizontalAlignment.Left,
            TextAlignment = TextAlignment.Center,
        };
        field.Children.Add(box);
        panel.Children.Add(field);
        return box;
    }

    private static int AutoNumber(TextBox? box, int fallback) =>
        box != null && int.TryParse(box.Text.Trim(), out int value) ? value : fallback;

    private PopulationSettings ReadPopulationSettings() => new PopulationSettings
    {
        Enabled = _autoEnabled?.IsChecked == true,
        TargetPerRealm = AutoNumber(_autoTarget, PopulationSettings.DefaultTargetPerRealm),
        Cap36To49 = AutoNumber(_autoCap36To49, PopulationSettings.DefaultCap36To49),
        Cap50 = AutoNumber(_autoCap50, PopulationSettings.DefaultCap50),
        TotalCap = AutoNumber(_autoTotal, PopulationSettings.DefaultTotalCap),
        CreationMinutes = AutoNumber(_autoMinutes, PopulationSettings.DefaultCreationMinutes),
        CreationBatch = AutoNumber(_autoBatch, PopulationSettings.DefaultCreationBatch),
        CapMinutes = AutoNumber(_autoCapMinutes, PopulationSettings.DefaultCapMinutes),
        MaxParkedPerBand = AutoNumber(_autoMaxParked, PopulationSettings.DefaultMaxParkedPerBand),
    }.Clamped();

    private void SavePopulationSettings()
    {
        try
        {
            PopulationSettings values = ReadPopulationSettings();
            values.Save(_install.Database, _server.IsFullyStopped);
            _populationSettings = values;
            _populationManager?.UpdateSettings(values);
            SetPopulationSettings(values);
            if (_autoStatus != null)
                _autoStatus.Text = "Saved. The dashboard applies these settings on its next cycle.";
            UpdatePopulationSettingsState();
            _ = RefreshDashboardAsync();
        }
        catch (Exception exception)
        {
            if (_autoStatus != null) _autoStatus.Text = "Not saved: " + exception.Message;
        }
    }

    internal void ReloadPopulationSettings()
    {
        _populationSettings = PopulationSettings.Load(_install.Database);
        _populationManager?.UpdateSettings(_populationSettings);
        SetPopulationSettings(_populationSettings);
        UpdatePopulationSettingsState();
        UpdatePopulationSummary();
    }

    private void SetPopulationSettings(PopulationSettings settings)
    {
        _autoEnabled!.IsChecked = settings.Enabled;
        _autoTarget!.Text = settings.TargetPerRealm.ToString();
        _autoCap36To49!.Text = settings.Cap36To49.ToString();
        _autoCap50!.Text = settings.Cap50.ToString();
        _autoTotal!.Text = settings.TotalCap.ToString();
        _autoMinutes!.Text = settings.CreationMinutes.ToString();
        _autoBatch!.Text = settings.CreationBatch.ToString();
        _autoCapMinutes!.Text = settings.CapMinutes.ToString();
        _autoMaxParked!.Text = settings.MaxParkedPerBand.ToString();
    }

    private void UpdatePopulationSettingsState()
    {
        if (_autoSave == null) return;
        bool stopped = _server.IsFullyStopped();
        foreach (TextBox? box in new[] { _autoTarget, _autoCap36To49, _autoCap50, _autoTotal, _autoMinutes, _autoBatch, _autoCapMinutes, _autoMaxParked })
            if (box != null) box.IsEnabled = stopped;
        if (_autoEnabled != null) _autoEnabled.IsEnabled = stopped;
        _autoSave.IsEnabled = stopped;
        if (!stopped)
        {
            if (_autoStatus != null) _autoStatus.Text = "Locked: stop the server to change auto population.";
        }
        else if (_autoStatus != null && (_autoStatus.Text.Length == 0 || _autoStatus.Text.StartsWith("Locked", StringComparison.Ordinal)))
        {
            _autoStatus.Text = "Dashboard creates level-1 bots; the server picks them up without restart.";
        }
    }

    private void UpdatePopulationSummary()
    {
        if (_autoSummary == null) return;
        var lines = new List<string>();
        foreach (string realm in new[] { "Albion", "Midgard", "Hibernia" })
            foreach ((int minimum, string label, int cap) in new[]
                     {
                         (36, "36–49", _populationSettings.Cap36To49),
                         (50, "50", _populationSettings.Cap50),
                     })
            {
                List<BotRow> bots = _bots.Where(bot => bot.BotId.HasValue && !bot.DeletionQueued &&
                        bot.Realm == realm &&
                        (minimum == 36 ? bot.Level is >= 36 and <= 49 : bot.Level >= 50))
                    .ToList();
                int parked = bots.Count(bot => string.Equals(bot.ParkingDesired, "parked",
                    StringComparison.OrdinalIgnoreCase));
                int active = bots.Count - parked;
                int online = bots.Count(bot => bot.IsOnline);
                int pausable = bots.Count(bot => bot.IsOnline && bot.ParkingPausable && !bot.ParkingInGroup &&
                    !string.Equals(bot.ParkingDesired, "parked", StringComparison.OrdinalIgnoreCase));
                lines.Add($"{realm} {label}: {active}/{cap} active · {bots.Count} total · {parked} parked · " +
                          $"{online} online · {pausable} pausable");
            }

        _autoSummary.Text = string.Join(Environment.NewLine, lines);
    }

    private void ReportPopulation(string message) =>
        Dispatcher.InvokeAsync(() =>
        {
            SetFooter(message);
            if (_autoStatus != null) _autoStatus.Text = message;
        });

    private void ReportPopulationCreated() =>
        Dispatcher.InvokeAsync(async () => await RefreshDashboardAsync());
}
