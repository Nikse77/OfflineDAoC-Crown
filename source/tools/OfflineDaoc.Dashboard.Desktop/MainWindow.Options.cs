using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// The "Options" tab. Every option is saved the moment it changes, but only with the server fully stopped,
/// because the server reads these values once at startup.
/// </summary>
public partial class MainWindow
{
    private sealed record XpRateOption(double Multiplier, string Label)
    {
        public override string ToString() => Label;
    }

    private bool _loadingOptions;
    private bool _savingOptions;
    private int _appliedLoginMinimum = 1, _appliedLoginMaximum, _appliedStartupRamp = 15, _appliedClientVisibilityDistance = 6000;
    private int _appliedRelicRaidAttackers = 80, _appliedRelicRaidDefenders = 32, _appliedRelicRaidThirdRealm;
    private int _appliedRelicRaidMusterMissingGroups = 2, _appliedDragonRaidAttackers = 80;
    private int _appliedRaidMarchLeaderSpeedSongReduction = 15;
    private int _appliedDragonAttackDamageCap = 900;

    private void SetUpOptions()
    {
        foreach (ComboBox selector in new[] { PlayerXpRate, BotXpRate })
        {
            selector.Items.Add(new XpRateOption(1, "1×  Original"));
            selector.Items.Add(new XpRateOption(2, "2×"));
            selector.Items.Add(new XpRateOption(3, "3×"));
            selector.Items.Add(new XpRateOption(5, "5×"));
            selector.Items.Add(new XpRateOption(10, "10×"));
        }

        PlayerXpRate.SelectionChanged += async (_, _) => await SaveXpRateAsync("xp_rate", PlayerXpRate);
        BotXpRate.SelectionChanged += async (_, _) => await SaveXpRateAsync("bot_xp_rate", BotXpRate);
        MakeMeGm.Click += async (_, _) => await SaveGmSettingAsync();
        RvrAnnouncements.Click += async (_, _) => await SaveAnnouncementSettingAsync();
        PveAnnouncements.Click += async (_, _) => await SaveAnnouncementSettingAsync();
        AutoFace.Click += async (_, _) => await SaveAutoFaceSettingAsync();
        FairplayMode.Click += async (_, _) => await SaveFairplaySettingAsync();
        DisableWinterEvent.Click += async (_, _) => await SaveDisableWinterEventAsync();
        AlliedBotsOnMap.Click += async (_, _) => await SaveMapBotsAsync();
        EnemyBotsOnMap.Click += async (_, _) => await SaveMapBotsAsync();

        CommitOnLeave(LoginMinimumLevel, 1, 50, async () => await SaveLoginRangeAsync());
        CommitOnLeave(LoginMaximumLevel, 0, 50, async () => await SaveLoginRangeAsync());
        CommitOnLeave(StartupRampMinutes, 0, 60, async () => await SaveStartupRampAsync());
        CommitOnLeave(ClientVisibilityDistance, 6000, 12000, async () => await SaveClientVisibilityDistanceAsync());
        CommitOnLeave(RelicRaidAttackers, ServerSettings.RelicRaidAttackersMinimum, ServerSettings.RelicRaidAttackersMaximum, async () => await SaveRelicRaidNumbersAsync());
        CommitOnLeave(RelicRaidDefenders, 0, ServerSettings.RelicRaidOthersMaximum, async () => await SaveRelicRaidNumbersAsync());
        CommitOnLeave(RelicRaidThirdRealm, 0, ServerSettings.RelicRaidOthersMaximum, async () => await SaveRelicRaidNumbersAsync());
        CommitOnLeave(RelicRaidMusterMissingGroups, ServerSettings.RaidMusterMissingGroupsMinimum, ServerSettings.RaidMusterMissingGroupsMaximum, async () => await SaveRelicRaidNumbersAsync());
        CommitOnLeave(DragonRaidAttackers, ServerSettings.RelicRaidAttackersMinimum, ServerSettings.RelicRaidAttackersMaximum, async () => await SaveRelicRaidNumbersAsync());
        CommitOnLeave(RaidMarchLeaderSpeedSongReduction, ServerSettings.RaidMarchLeaderSpeedSongReductionMinimum,
            ServerSettings.RaidMarchLeaderSpeedSongReductionMaximum, async () => await SaveRelicRaidNumbersAsync());
        CommitOnLeave(DragonAttackDamageCap, ServerSettings.DragonAttackDamageCapMinimum,
            ServerSettings.DragonAttackDamageCapMaximum, async () => await SaveRelicRaidNumbersAsync());
        CommitRegenOnLeave(ManaRegenModifier, "mana_regen_amount_modifier");
        CommitRegenOnLeave(EnduranceRegenModifier, "endurance_regen_amount_modifier");
        CommitBotRr3RpRateOnLeave(BotRr3RpRate);
    }

    private double _appliedManaRegen = 1, _appliedEnduranceRegen = 1;
    private double _appliedBotRr3RpRate = 0.25;

    private static double ParseModifier(string text, double fallback)
    {
        string normalized = text.Trim().Replace(',', '.');
        return double.TryParse(normalized, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double parsed)
            ? Math.Clamp(parsed, 0.1, 50)
            : fallback;
    }

    /// <summary>A decimal multiplier box (0.1 to 50) that saves when it is left or Enter is pressed and the value changed.</summary>
    private void CommitRegenOnLeave(TextBox box, string key)
    {
        async Task Commit()
        {
            if (_loadingOptions || _savingOptions) return;
            double applied = key == "mana_regen_amount_modifier" ? _appliedManaRegen : _appliedEnduranceRegen;
            double value = ParseModifier(box.Text, applied);
            box.Text = value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            if (Math.Abs(value - applied) < 0.0005) return;
            await SaveRegenModifierAsync(box, key, value);
        }

        box.LostFocus += async (_, _) => await Commit();
        box.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await Commit();
        };
    }

    private async Task SaveRegenModifierAsync(TextBox box, string key, double value)
    {
        if (_server.IsRunningOrPresent())
        {
            MessageBox.Show(this, "Stop the server before changing the regeneration multipliers.", "Server is running");
            await RefreshDashboardAsync();
            return;
        }

        string label = key == "mana_regen_amount_modifier" ? "MANA" : "ENDURANCE";
        _savingOptions = true;
        box.IsEnabled = StartButton.IsEnabled = false;
        OptionsStatus.Text = $"APPLYING {label} REGEN ×{value:0.###}…";
        OptionsStatus.Foreground = Res("Ok");
        try
        {
            await Task.Run(() => _settings.PersistRegenModifier(key, value));
            OptionsStatus.Text = $"APPLIED {label} REGEN ×{value:0.###}. It will be used on the next server startup.";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Unable to save the regeneration multiplier"); }
        finally
        {
            _savingOptions = false;
            await RefreshDashboardAsync();
        }
    }

    /// <summary>A number box that clamps to its range (as the launcher's spin boxes do) and saves when it is left or Enter is pressed.</summary>
    private void CommitOnLeave(TextBox box, int minimum, int maximum, Func<Task> save)
    {
        async Task Commit()
        {
            if (_loadingOptions) return;
            int value = int.TryParse(box.Text.Trim(), out int parsed) ? parsed : minimum;
            value = Math.Clamp(value, minimum, maximum);
            box.Text = value.ToString();
            int applied = ReferenceEquals(box, LoginMinimumLevel) ? _appliedLoginMinimum
                : ReferenceEquals(box, LoginMaximumLevel) ? _appliedLoginMaximum
                : ReferenceEquals(box, ClientVisibilityDistance) ? _appliedClientVisibilityDistance
                : ReferenceEquals(box, RelicRaidAttackers) ? _appliedRelicRaidAttackers
                : ReferenceEquals(box, RelicRaidDefenders) ? _appliedRelicRaidDefenders
                : ReferenceEquals(box, RelicRaidThirdRealm) ? _appliedRelicRaidThirdRealm
                : ReferenceEquals(box, RelicRaidMusterMissingGroups) ? _appliedRelicRaidMusterMissingGroups
                : ReferenceEquals(box, DragonRaidAttackers) ? _appliedDragonRaidAttackers
                : ReferenceEquals(box, RaidMarchLeaderSpeedSongReduction) ? _appliedRaidMarchLeaderSpeedSongReduction
                : ReferenceEquals(box, DragonAttackDamageCap) ? _appliedDragonAttackDamageCap
                : _appliedStartupRamp;
            if (value == applied) return;
            await save();
        }

        box.LostFocus += async (_, _) => await Commit();
        box.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await Commit();
        };
    }

    private int Number(TextBox box, int minimum, int maximum) =>
        Math.Clamp(int.TryParse(box.Text.Trim(), out int value) ? value : minimum, minimum, maximum);

    private void UpdateOptionControls(DashboardSnapshot snapshot)
    {
        _loadingOptions = true;
        try
        {
            SelectXpRate(PlayerXpRate, snapshot.PlayerXpRate);
            SelectXpRate(BotXpRate, snapshot.BotXpRate);
            bool editable = snapshot.ServerState == "Stopped" && !_savingOptions;
            PlayerXpRate.IsEnabled = editable;
            BotXpRate.IsEnabled = editable;
            BotRr3RpRate.IsEnabled = editable;
            _appliedLoginMinimum = Math.Clamp(snapshot.LoginMinimumLevel, 1, 50);
            _appliedLoginMaximum = Math.Clamp(snapshot.LoginMaximumLevel, 0, 50);
            _appliedStartupRamp = Math.Clamp(snapshot.StartupRampMinutes, 0, 60);
            _appliedClientVisibilityDistance = Math.Clamp(snapshot.ClientVisibilityDistance, 6000, 12000);
            LoginMinimumLevel.Text = _appliedLoginMinimum.ToString();
            LoginMaximumLevel.Text = _appliedLoginMaximum.ToString();
            StartupRampMinutes.Text = _appliedStartupRamp.ToString();
            ClientVisibilityDistance.Text = _appliedClientVisibilityDistance.ToString();
            LoginMinimumLevel.IsEnabled = editable;
            LoginMaximumLevel.IsEnabled = editable;
            StartupRampMinutes.IsEnabled = editable;
            ClientVisibilityDistance.IsEnabled = editable;
            _appliedRelicRaidAttackers = Math.Clamp(snapshot.RelicRaidAttackers, ServerSettings.RelicRaidAttackersMinimum, ServerSettings.RelicRaidAttackersMaximum);
            _appliedRelicRaidDefenders = Math.Clamp(snapshot.RelicRaidDefenders, 0, ServerSettings.RelicRaidOthersMaximum);
            _appliedRelicRaidThirdRealm = Math.Clamp(snapshot.RelicRaidThirdRealm, 0, ServerSettings.RelicRaidOthersMaximum);
            _appliedRelicRaidMusterMissingGroups = Math.Clamp(snapshot.RelicRaidMusterMissingGroups, ServerSettings.RaidMusterMissingGroupsMinimum, ServerSettings.RaidMusterMissingGroupsMaximum);
            RelicRaidAttackers.Text = _appliedRelicRaidAttackers.ToString();
            RelicRaidDefenders.Text = _appliedRelicRaidDefenders.ToString();
            RelicRaidThirdRealm.Text = _appliedRelicRaidThirdRealm.ToString();
            _appliedDragonRaidAttackers = Math.Clamp(snapshot.DragonRaidAttackers, ServerSettings.RelicRaidAttackersMinimum, ServerSettings.RelicRaidAttackersMaximum);
            _appliedRaidMarchLeaderSpeedSongReduction = Math.Clamp(snapshot.RaidMarchLeaderSpeedSongReduction,
                ServerSettings.RaidMarchLeaderSpeedSongReductionMinimum, ServerSettings.RaidMarchLeaderSpeedSongReductionMaximum);
            _appliedDragonAttackDamageCap = Math.Clamp(snapshot.DragonAttackDamageCap,
                ServerSettings.DragonAttackDamageCapMinimum, ServerSettings.DragonAttackDamageCapMaximum);
            RelicRaidMusterMissingGroups.Text = _appliedRelicRaidMusterMissingGroups.ToString();
            DragonRaidAttackers.Text = _appliedDragonRaidAttackers.ToString();
            RaidMarchLeaderSpeedSongReduction.Text = _appliedRaidMarchLeaderSpeedSongReduction.ToString();
            DragonAttackDamageCap.Text = _appliedDragonAttackDamageCap.ToString();
            RelicRaidAttackers.IsEnabled = RelicRaidDefenders.IsEnabled = RelicRaidThirdRealm.IsEnabled = RelicRaidMusterMissingGroups.IsEnabled =
                DragonRaidAttackers.IsEnabled = RaidMarchLeaderSpeedSongReduction.IsEnabled = DragonAttackDamageCap.IsEnabled = editable;
            PopulationState.Text = snapshot.PopulationEnabled ? "ON" : "OFF";
            MakeMeGm.IsChecked = snapshot.MakeMeGm;
            MakeMeGm.IsEnabled = editable;
            RvrAnnouncements.IsChecked = snapshot.RvrAnnouncements;
            RvrAnnouncements.IsEnabled = editable;
            PveAnnouncements.IsChecked = snapshot.PveAnnouncements;
            PveAnnouncements.IsEnabled = editable;
            AutoFace.IsChecked = snapshot.AutoFace;
            AutoFace.IsEnabled = editable;
            FairplayMode.IsChecked = snapshot.FairplayMode;
            FairplayMode.IsEnabled = editable;
            DisableWinterEvent.IsChecked = snapshot.DisableWinterEvent;
            DisableWinterEvent.IsEnabled = editable;
            AlliedBotsOnMap.IsChecked = snapshot.SendAlliedBots;
            AlliedBotsOnMap.IsEnabled = editable;
            EnemyBotsOnMap.IsChecked = snapshot.SendEnemyBots;
            EnemyBotsOnMap.IsEnabled = editable;
            _appliedManaRegen = Math.Clamp(snapshot.ManaRegenModifier, 0.1, 50);
            _appliedEnduranceRegen = Math.Clamp(snapshot.EnduranceRegenModifier, 0.1, 50);
            ManaRegenModifier.Text = _appliedManaRegen.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            EnduranceRegenModifier.Text = _appliedEnduranceRegen.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            ManaRegenModifier.IsEnabled = editable;
            EnduranceRegenModifier.IsEnabled = editable;
            _appliedBotRr3RpRate = Math.Clamp(snapshot.BotRr3RpRate, 0, 1);
            BotRr3RpRate.Text = _appliedBotRr3RpRate.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            if (_savingOptions)
            {
                OptionsStatus.Foreground = Res("Ok");
                return;
            }

            OptionsStatus.Text = editable
                ? "Server stopped — changes are saved for the next startup."
                : "OPTIONS LOCKED — stop the server before changing these settings.";
            OptionsStatus.Foreground = editable ? Res("Ok") : Res("Muted");
        }
        finally
        {
            _loadingOptions = false;
        }
    }

    private static void SelectXpRate(ComboBox selector, double rate)
    {
        XpRateOption? match = selector.Items.Cast<XpRateOption>().FirstOrDefault(option => Math.Abs(option.Multiplier - rate) < 0.001);
        if (match == null)
        {
            match = new XpRateOption(rate, $"{rate:0.###}×  Custom");
            selector.Items.Add(match);
        }

        selector.SelectedItem = match;
    }

    private async Task SaveXpRateAsync(string key, ComboBox selector)
    {
        if (_loadingOptions || _savingOptions || selector.SelectedItem is not XpRateOption option)
            return;
        if (_server.IsRunningOrPresent())
        {
            MessageBox.Show(this, "Experience rates can only be changed while the server is fully stopped.",
                "Server is running", MessageBoxButton.OK, MessageBoxImage.Information);
            await RefreshDashboardAsync();
            return;
        }

        _savingOptions = true;
        PlayerXpRate.IsEnabled = BotXpRate.IsEnabled = MakeMeGm.IsEnabled = StartButton.IsEnabled = false;
        OptionsStatus.Foreground = Res("Ok");
        OptionsStatus.Text = $"APPLYING {option.Label} TO {(key == "xp_rate" ? "YOUR PLAYER XP" : "AUTONOMOUS BOT XP")}…";
        try
        {
            await Task.Run(() => _settings.PersistXpRate(key, option.Multiplier));
            OptionsStatus.Text = $"APPLIED {option.Label}. It will be used on the next server startup.";
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Unable to save XP rate", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _savingOptions = false;
            await RefreshDashboardAsync();
        }
    }

    private static double ParseBotRr3RpRate(string text, double fallback)
    {
        string normalized = text.Trim().Replace(',', '.');
        if (!double.TryParse(normalized, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double parsed) || !double.IsFinite(parsed))
            return fallback;
        return Math.Clamp(parsed, 0, 1);
    }

    /// <summary>A decimal box (0 to 1) for the bot realm point rate; saves when it is left or Enter is pressed.</summary>
    private void CommitBotRr3RpRateOnLeave(TextBox box)
    {
        async Task Commit()
        {
            if (_loadingOptions || _savingOptions) return;
            double value = ParseBotRr3RpRate(box.Text, _appliedBotRr3RpRate);
            box.Text = value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            if (Math.Abs(value - _appliedBotRr3RpRate) < 0.0005) return;
            await SaveBotRr3RpRateAsync(box, value);
        }

        box.LostFocus += async (_, _) => await Commit();
        box.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await Commit();
        };
    }

    private async Task SaveBotRr3RpRateAsync(TextBox box, double value)
    {
        if (_server.IsRunningOrPresent())
        {
            MessageBox.Show(this, "Stop the server before changing the autonomous bot realm point rate.", "Server is running");
            await RefreshDashboardAsync();
            return;
        }

        _savingOptions = true;
        box.IsEnabled = StartButton.IsEnabled = false;
        OptionsStatus.Text = $"APPLYING AUTONOMOUS BOT RP ×{value:0.###}…";
        OptionsStatus.Foreground = Res("Ok");
        try
        {
            await Task.Run(() => _settings.PersistBotRr3RpRate(value));
            OptionsStatus.Text = $"APPLIED AUTONOMOUS BOT RP ×{value:0.###}. It will be used on the next server startup.";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Unable to save the realm point rate"); }
        finally
        {
            _savingOptions = false;
            await RefreshDashboardAsync();
        }
    }

    private async Task SaveAnnouncementSettingAsync()
    {
        if (_loadingOptions || _savingOptions) return;
        bool rvr = RvrAnnouncements.IsChecked == true;
        bool pve = PveAnnouncements.IsChecked == true;
        if (_server.IsRunningOrPresent())
        {
            MessageBox.Show(this, "Stop the server before changing announcements.", "Server is running");
            await RefreshDashboardAsync();
            return;
        }

        _savingOptions = true;
        RvrAnnouncements.IsEnabled = PveAnnouncements.IsEnabled = MakeMeGm.IsEnabled = PlayerXpRate.IsEnabled = BotXpRate.IsEnabled = StartButton.IsEnabled = false;
        OptionsStatus.Text = "APPLYING ANNOUNCEMENT SETTINGS…";
        OptionsStatus.Foreground = Res("Ok");
        try { await Task.Run(() => _settings.PersistAnnouncements(rvr, pve)); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Unable to save announcement setting"); }
        finally
        {
            _savingOptions = false;
            await RefreshDashboardAsync();
        }
    }

    private async Task SaveAutoFaceSettingAsync()
    {
        if (_loadingOptions || _savingOptions) return;
        bool enabled = AutoFace.IsChecked == true;
        if (_server.IsRunningOrPresent())
        {
            MessageBox.Show(this, "Stop the server before changing auto face (in game, use /autoface on or /autoface off).", "Server is running");
            await RefreshDashboardAsync();
            return;
        }

        _savingOptions = true;
        AutoFace.IsEnabled = RvrAnnouncements.IsEnabled = PveAnnouncements.IsEnabled = MakeMeGm.IsEnabled = PlayerXpRate.IsEnabled = BotXpRate.IsEnabled = StartButton.IsEnabled = false;
        OptionsStatus.Text = "APPLYING AUTO FACE SETTING…";
        OptionsStatus.Foreground = Res("Ok");
        try { await Task.Run(() => _settings.PersistAutoFace(enabled)); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Unable to save the auto face setting"); }
        finally
        {
            _savingOptions = false;
            await RefreshDashboardAsync();
        }
    }

    // Owner 2026-11-25: fairplay mode (server property fairplay_mode), read by AutonomousFairplay at startup.
    private async Task SaveFairplaySettingAsync()
    {
        if (_loadingOptions || _savingOptions) return;
        bool enabled = FairplayMode.IsChecked == true;
        if (_server.IsRunningOrPresent())
        {
            MessageBox.Show(this, "Stop the server before changing fairplay mode.", "Server is running");
            await RefreshDashboardAsync();
            return;
        }

        _savingOptions = true;
        FairplayMode.IsEnabled = AutoFace.IsEnabled = RvrAnnouncements.IsEnabled = PveAnnouncements.IsEnabled = MakeMeGm.IsEnabled =
            PlayerXpRate.IsEnabled = BotXpRate.IsEnabled = StartButton.IsEnabled = false;
        OptionsStatus.Text = "APPLYING FAIRPLAY SETTING…";
        OptionsStatus.Foreground = Res("Ok");
        try { await Task.Run(() => _settings.PersistFairplay(enabled)); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Unable to save the fairplay setting"); }
        finally
        {
            _savingOptions = false;
            await RefreshDashboardAsync();
        }
    }

    // Owner 2026-12-12: one switch disables the whole Midwinter event (server property disable_winter_event).
    private async Task SaveDisableWinterEventAsync()
    {
        if (_loadingOptions || _savingOptions) return;
        bool disabled = DisableWinterEvent.IsChecked == true;
        if (_server.IsRunningOrPresent())
        {
            MessageBox.Show(this, "Stop the server before changing the winter event setting.", "Server is running");
            await RefreshDashboardAsync();
            return;
        }

        _savingOptions = true;
        DisableWinterEvent.IsEnabled = FairplayMode.IsEnabled = AutoFace.IsEnabled = RvrAnnouncements.IsEnabled =
            PveAnnouncements.IsEnabled = MakeMeGm.IsEnabled = PlayerXpRate.IsEnabled = BotXpRate.IsEnabled =
            StartButton.IsEnabled = false;
        OptionsStatus.Text = "APPLYING WINTER EVENT SETTING…";
        OptionsStatus.Foreground = Res("Ok");
        try { await Task.Run(() => _settings.PersistDisableWinterEvent(disabled)); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Unable to save the winter event setting"); }
        finally
        {
            _savingOptions = false;
            await RefreshDashboardAsync();
        }
    }

    // Owner 2026-11-29: autonomous bot dots on the minimap and realm map (server properties bot_map_allied and
    // bot_map_enemy), read by AutonomousBotMapMarkers at startup. The client colours them by realm.
    private async Task SaveMapBotsAsync()
    {
        if (_loadingOptions || _savingOptions) return;
        bool allied = AlliedBotsOnMap.IsChecked == true;
        bool enemy = EnemyBotsOnMap.IsChecked == true;
        if (_server.IsRunningOrPresent())
        {
            MessageBox.Show(this, "Stop the server before changing the bot map settings.", "Server is running");
            await RefreshDashboardAsync();
            return;
        }

        _savingOptions = true;
        AlliedBotsOnMap.IsEnabled = EnemyBotsOnMap.IsEnabled = FairplayMode.IsEnabled = StartButton.IsEnabled = false;
        OptionsStatus.Text = "APPLYING THE BOT MAP SETTINGS...";
        OptionsStatus.Foreground = Res("Ok");
        try
        {
            await Task.Run(() => _settings.PersistMapBots(allied, enemy));
            OptionsStatus.Text = $"APPLIED: allied bots {(allied ? "shown" : "hidden")}, enemy bots {(enemy ? "shown" : "hidden")}. It will be used on the next server startup.";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Unable to save the bot map settings"); }
        finally
        {
            _savingOptions = false;
            await RefreshDashboardAsync();
        }
    }

    // Owner 2026-11-03: the level range of the gamebots that may log in (server properties login_minimum_level and
    // login_maximum_level, read by AutonomousPopulationController). Saved with the server stopped, used at the next startup.
    private async Task SaveLoginRangeAsync()
    {
        if (_loadingOptions || _savingOptions) return;
        int minimum = Number(LoginMinimumLevel, 1, 50);
        int maximum = Number(LoginMaximumLevel, 0, 50);
        if (_server.IsRunningOrPresent())
        {
            MessageBox.Show(this, "Stop the server before changing the login level range.", "Server is running");
            await RefreshDashboardAsync();
            return;
        }

        if (maximum != 0 && maximum < minimum)
        {
            OptionsStatus.Text = "The upper login level is below the lower one; 0 means no upper limit.";
            OptionsStatus.Foreground = Res("Muted");
            return;
        }

        _savingOptions = true;
        LoginMinimumLevel.IsEnabled = LoginMaximumLevel.IsEnabled = StartButton.IsEnabled = false;
        OptionsStatus.Text = "APPLYING THE LOGIN LEVEL RANGE…";
        OptionsStatus.Foreground = Res("Ok");
        try
        {
            await Task.Run(() => _settings.PersistLoginRange(minimum, maximum));
            OptionsStatus.Text = maximum == 0
                ? $"APPLIED: bots from level {minimum} log in. It will be used on the next server startup."
                : $"APPLIED: bots from level {minimum} to {maximum} log in. It will be used on the next server startup.";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Unable to save the login level range"); }
        finally
        {
            _savingOptions = false;
            await RefreshDashboardAsync();
        }
    }

    // Owner 2026-11-04: startup_ramp_minutes, saved with the server stopped like the login level range, used at the next startup.
    private async Task SaveStartupRampAsync()
    {
        if (_loadingOptions || _savingOptions) return;
        int minutes = Number(StartupRampMinutes, 0, 60);
        if (_server.IsRunningOrPresent())
        {
            MessageBox.Show(this, "Stop the server before changing the startup ramp.", "Server is running");
            await RefreshDashboardAsync();
            return;
        }

        _savingOptions = true;
        StartupRampMinutes.IsEnabled = StartButton.IsEnabled = false;
        OptionsStatus.Text = "APPLYING THE STARTUP RAMP…";
        OptionsStatus.Foreground = Res("Ok");
        try
        {
            await Task.Run(() => _settings.PersistStartupRamp(minutes));
            OptionsStatus.Text = minutes == 0
                ? "APPLIED: all the bots log in at once. It will be used on the next server startup."
                : $"APPLIED: the bots log in over {minutes} minutes (fewer bots, less time). It will be used on the next server startup.";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Unable to save the startup ramp"); }
        finally
        {
            _savingOptions = false;
            await RefreshDashboardAsync();
        }
    }

    private async Task SaveClientVisibilityDistanceAsync()
    {
        if (_loadingOptions || _savingOptions) return;
        int distance = Number(ClientVisibilityDistance, 6000, 12000);
        if (_server.IsRunningOrPresent())
        {
            MessageBox.Show(this, "Stop the server before changing the client visibility distance.", "Server is running");
            await RefreshDashboardAsync();
            return;
        }

        _savingOptions = true;
        ClientVisibilityDistance.IsEnabled = StartButton.IsEnabled = false;
        OptionsStatus.Text = $"APPLYING CLIENT VISIBILITY {distance}...";
        OptionsStatus.Foreground = Res("Ok");
        try
        {
            await Task.Run(() => _settings.PersistClientVisibilityDistance(distance));
            OptionsStatus.Text = $"APPLIED: objects and players are sent to clients within {distance} units. It will be used on the next server startup.";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Unable to save the client visibility distance"); }
        finally
        {
            _savingOptions = false;
            await RefreshDashboardAsync();
        }
    }

    private async Task SaveRelicRaidNumbersAsync()
    {
        if (_loadingOptions || _savingOptions) return;
        int attackers = Number(RelicRaidAttackers, ServerSettings.RelicRaidAttackersMinimum, ServerSettings.RelicRaidAttackersMaximum);
        int defenders = Number(RelicRaidDefenders, 0, ServerSettings.RelicRaidOthersMaximum);
        int thirdRealm = Number(RelicRaidThirdRealm, 0, ServerSettings.RelicRaidOthersMaximum);
        int musterMissingGroups = Number(RelicRaidMusterMissingGroups, ServerSettings.RaidMusterMissingGroupsMinimum, ServerSettings.RaidMusterMissingGroupsMaximum);
        int dragonAttackers = Number(DragonRaidAttackers, ServerSettings.RelicRaidAttackersMinimum, ServerSettings.RelicRaidAttackersMaximum);
        int speedSongReduction = Number(RaidMarchLeaderSpeedSongReduction, ServerSettings.RaidMarchLeaderSpeedSongReductionMinimum,
            ServerSettings.RaidMarchLeaderSpeedSongReductionMaximum);
        int dragonDamageCap = Number(DragonAttackDamageCap, ServerSettings.DragonAttackDamageCapMinimum,
            ServerSettings.DragonAttackDamageCapMaximum);
        if (_server.IsRunningOrPresent())
        {
            MessageBox.Show(this, "Stop the server before changing the relic raid numbers.", "Server is running");
            await RefreshDashboardAsync();
            return;
        }

        _savingOptions = true;
        RelicRaidAttackers.IsEnabled = RelicRaidDefenders.IsEnabled = RelicRaidThirdRealm.IsEnabled = RelicRaidMusterMissingGroups.IsEnabled =
            DragonRaidAttackers.IsEnabled = RaidMarchLeaderSpeedSongReduction.IsEnabled = DragonAttackDamageCap.IsEnabled = StartButton.IsEnabled = false;
        OptionsStatus.Text = $"APPLYING RAID NUMBERS {attackers}/{defenders}/{thirdRealm} missing={musterMissingGroups} dragon={dragonAttackers} song-={speedSongReduction}% cap={dragonDamageCap}...";
        OptionsStatus.Foreground = Res("Ok");
        try
        {
            await Task.Run(() =>
            {
                _settings.PersistRelicRaidNumbers(attackers, defenders, thirdRealm, musterMissingGroups, dragonAttackers);
                _settings.PersistRaidMarchLeaderSpeedSongReduction(speedSongReduction);
                _settings.PersistDragonAttackDamageCap(dragonDamageCap);
            });
            OptionsStatus.Text = $"APPLIED: relic raids with {attackers} attackers, {defenders} defenders, {thirdRealm} third-realm bots and at most {musterMissingGroups} missing group(s) at the opening muster; dragon raids with {dragonAttackers} bots and a {dragonDamageCap} damage cap per hit (0 = no cap); march leader speed song reduced by {speedSongReduction}%. They will be used on the next server startup.";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Unable to save the relic raid numbers"); }
        finally
        {
            _savingOptions = false;
            await RefreshDashboardAsync();
        }
    }

    private async Task SaveGmSettingAsync()
    {
        if (_loadingOptions || _savingOptions) return;
        bool enabled = MakeMeGm.IsChecked == true;
        if (_server.IsRunningOrPresent())
        {
            MessageBox.Show(this, "Stop the server before changing GM access.", "Server is running");
            await RefreshDashboardAsync();
            return;
        }

        _savingOptions = true;
        MakeMeGm.IsEnabled = PlayerXpRate.IsEnabled = BotXpRate.IsEnabled = StartButton.IsEnabled = false;
        OptionsStatus.Text = "APPLYING GM SETTING…";
        OptionsStatus.Foreground = Res("Ok");
        try { await Task.Run(() => _settings.PersistGm(enabled)); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Unable to save GM setting"); }
        finally
        {
            _savingOptions = false;
            await RefreshDashboardAsync();
        }
    }
}
