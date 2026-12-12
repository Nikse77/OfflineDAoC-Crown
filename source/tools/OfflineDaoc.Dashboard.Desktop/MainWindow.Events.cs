using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// One row of the "Realm Events" table: an objective with its cooldown and stage texts, which depend on the
/// clock and are recomputed every second.
/// </summary>
internal sealed class EventView : INotifyPropertyChanged
{
    private readonly Func<long> _elapsedMilliseconds;

    public EventView(RvrObjective objective, Func<long> elapsedMilliseconds)
    {
        Objective = objective;
        _elapsedMilliseconds = elapsedMilliseconds;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public RvrObjective Objective { get; }
    public string Id => Objective.Id;
    public string Marker => Objective.Marker;
    public string Name => Objective.Name;
    // Owner 2026-11-20: an active event shows its attacker beside the owner ("Midgard (attacked by Albion)").
    public string Owner => Objective.IsActiveEvent && Objective.Attacker.Length > 0 ? $"{Objective.Owner} (attacked by {Objective.Attacker})" : Objective.Owner;
    public string State => Objective.State;
    public string Location => Objective.Location;
    public string Forces => Objective.Forces;
    public string Carrier => Objective.Carrier;
    public long CooldownMilliseconds => Objective.CooldownMilliseconds;
    public long PhaseRemainingMilliseconds => Objective.PhaseRemainingMilliseconds;

    // Owner 2026-12-09: the order of the groups in the tab and in the kind filter.
    public int TypeOrder => Objective.Kind switch
    {
        "Relic keep" => 1,
        "Keep" => 2,
        "Dragon" => 3,
        "Epic dungeon" => 4,
        "Relic" => 5,
        "Patrol" => 6,
        "Neutral raid" => 7,
        _ => 8,
    };
    public string TypeGroup => TypeOrder.ToString("00");
    public string TypeLabel => Objective.Kind;
    public bool IsActive => Objective.IsActiveEvent;

    public string StatusKind =>
        Objective.State.Contains("rally", StringComparison.OrdinalIgnoreCase) ? "Rally"
        : Objective.State.StartsWith("SIEGE", StringComparison.OrdinalIgnoreCase) ||
          Objective.State.StartsWith("DROPPED", StringComparison.OrdinalIgnoreCase) ||
          Objective.State.StartsWith("RAID", StringComparison.OrdinalIgnoreCase) ||
          RelicRaidStatus.IsRelicRaid(Objective.State) || RelicRaidStatus.IsDragonRaid(Objective.State) ? "Battle"
        : Objective.State.StartsWith("ESCORT", StringComparison.OrdinalIgnoreCase) ||
          Objective.State.StartsWith("INTERCEPT", StringComparison.OrdinalIgnoreCase) ? "Carrier" : "";

    public string CooldownText => Objective.IsCatalogOnly ? "Unknown"
        : Objective.CooldownMilliseconds > 0 ? $"{Math.Ceiling(Objective.CooldownMilliseconds / 60000d)} min"
        : Objective.State == "Encounter unavailable" ? "Not ready"
        : Objective.Kind == "Relic" || Objective.State.StartsWith("RAID") || Objective.State.StartsWith("SIEGE") ||
          RelicRaidStatus.IsDragonRaid(Objective.State) ||
          Objective.State.Contains("rally", StringComparison.OrdinalIgnoreCase) ? "—" : "Ready";

    // Forced expeditions publish -1: they have no clock and run until stopped.
    public string StageText => Objective.PhaseRemainingMilliseconds < 0
        ? $"{Objective.Phase} (no time limit)"
        : Text.FormatEventTimer(Objective.Phase, Math.Max(0, Objective.PhaseRemainingMilliseconds - _elapsedMilliseconds()));

    public void TickClock() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StageText)));
}

/// <summary>The "Realm Events" tab: keeps and raids, their readiness, their members and the event commands. The relics are in the Frontiers tab.</summary>
public partial class MainWindow
{
    private List<EventView> _shownEvents = [];
    private bool _eventRequestPending;
    private DispatcherTimer? _eventStatusTimer;

    // A command result stays readable for a few seconds in the banner at the top of the tab.
    private static readonly Brush EventSuccessBackground = new SolidColorBrush(Color.FromRgb(31, 58, 31));
    private static readonly Brush EventSuccessBorder = new SolidColorBrush(Color.FromRgb(76, 175, 80));
    private static readonly Brush EventSuccessText = new SolidColorBrush(Color.FromRgb(200, 230, 201));
    private static readonly Brush EventFailureBackground = new SolidColorBrush(Color.FromRgb(58, 31, 31));
    private static readonly Brush EventFailureBorder = new SolidColorBrush(Color.FromRgb(224, 82, 82));
    private static readonly Brush EventFailureText = new SolidColorBrush(Color.FromRgb(255, 205, 210));
    private static readonly Brush EventNeutralBackground = new SolidColorBrush(Color.FromRgb(58, 50, 31));
    private static readonly Brush EventNeutralBorder = new SolidColorBrush(Color.FromRgb(201, 162, 39));
    private static readonly Brush EventNeutralText = new SolidColorBrush(Color.FromRgb(245, 233, 200));

    private void SetUpEvents()
    {
        EventRealm.ItemsSource = new[] { "All realms", "Albion", "Midgard", "Hibernia" };
        EventKind.ItemsSource = new[] { "All events", "Relic keep", "Keep", "Dragon", "Epic dungeon", "Patrol", "Neutral raid" };
        EventActingRealm.ItemsSource = new[] { "Albion", "Midgard", "Hibernia" };
        EventRealm.SelectedIndex = EventKind.SelectedIndex = EventActingRealm.SelectedIndex = 0;
        EventActiveOnly.IsChecked = true; // owner 2026-11-20: only the active events at first
        EventRealm.SelectionChanged += (_, _) => RenderRealmEvents();
        EventKind.SelectionChanged += (_, _) => RenderRealmEvents();
        EventSearch.TextChanged += (_, _) => RenderRealmEvents();
        EventActiveOnly.Click += (_, _) => RenderRealmEvents();
        foreach (DataGrid grid in EventGrids)
            grid.SelectionChanged += (_, _) => OnEventPicked(grid);
        EventGrid.PreviewMouseLeftButtonDown += EventGrid_PreviewMouseLeftButtonDown;
        EventStartButton.Click += async (_, _) => await SendEventCommandAsync("start");
        EventResetButton.Click += async (_, _) => await SendEventCommandAsync("reset-cooldown");
        EventStopButton.Click += async (_, _) => await SendEventCommandAsync("stop");
        EventStartButton.IsEnabled = EventResetButton.IsEnabled = EventStopButton.IsEnabled = false;
    }

    private void ShowEventStatus(string message, bool? success)
    {
        (EventStatusBanner.Background, EventStatusBanner.BorderBrush, EventStatus.Foreground) = success switch
        {
            true => (EventSuccessBackground, EventSuccessBorder, EventSuccessText),
            false => (EventFailureBackground, EventFailureBorder, EventFailureText),
            _ => (EventNeutralBackground, EventNeutralBorder, EventNeutralText),
        };
        EventStatus.Text = message;
        EventStatusBanner.Visibility = Visibility.Visible;
        if (_eventStatusTimer == null)
        {
            _eventStatusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            _eventStatusTimer.Tick += (_, _) =>
            {
                _eventStatusTimer.Stop();
                EventStatusBanner.Visibility = Visibility.Collapsed;
                EventStatus.Text = string.Empty;
            };
        }
        _eventStatusTimer.Stop();
        _eventStatusTimer.Start();
    }

    // The event catalogue must not disappear merely because the last saved snapshot predates PvE raids, or
    // because no server has been started yet. These are selectable descriptions only, never fabricated live readiness.
    private IEnumerable<RvrObjective> EventObjectives()
    {
        List<RvrObjective> current = _rvrWorld?.Objectives ?? [];
        foreach (RvrObjective row in current) yield return row;
        foreach (var (id, name, realm, kind) in new[]
        {
            ("dragon-albion", "Golestandt", "Albion", "Dragon"),
            ("dragon-midgard", "Gjalpinulva", "Midgard", "Dragon"),
            ("dragon-hibernia", "Cuuldurach", "Hibernia", "Dragon"),
            ("epic-albion", "Caer Sidi", "Albion", "Epic dungeon"),
            ("epic-midgard", "Tuscaran Glacier", "Midgard", "Epic dungeon"),
            ("epic-hibernia", "Galladoria", "Hibernia", "Epic dungeon"),
            ("summoners-albion", "Summoner's Hall", "Albion", "Neutral raid"),
            ("summoners-midgard", "Summoner's Hall", "Midgard", "Neutral raid"),
            ("summoners-hibernia", "Summoner's Hall", "Hibernia", "Neutral raid"),
            ("darkness-albion", "Darkness Falls", "Albion", "Neutral raid"),
            ("darkness-midgard", "Darkness Falls", "Midgard", "Neutral raid"),
            ("darkness-hibernia", "Darkness Falls", "Hibernia", "Neutral raid"),
        })
        {
            if (current.Any(row => row.Id == id || row.Kind == kind && row.Name == name && row.Owner == realm)) continue;
            yield return new RvrObjective(kind, name, realm, "Awaiting server snapshot", name, "",
                "Start the updated server and refresh for live readiness and cooldown", id, 0, true);
        }
    }

    private long EventElapsedMilliseconds() =>
        _rvrServerRunning && _rvrWorld?.Running == true
            ? (long)Math.Max(0, (DateTime.UtcNow - _rvrWorld.UpdatedUtc.ToUniversalTime()).TotalMilliseconds) : 0;

    // Owner 2026-12-09: one filterable grid replaces the six stacked lists; the kind filter selects the category.
    private DataGrid[] EventGrids => [EventGrid];
    private string? _pickedEventId;
    private bool _redrawingEvents;

    private void OnEventPicked(DataGrid grid)
    {
        if (_redrawingEvents || grid.SelectedItem is not EventView picked) return;
        _pickedEventId = picked.Id;
        _redrawingEvents = true;
        foreach (DataGrid other in EventGrids.Where(other => other != grid))
            other.SelectedItem = null;
        _redrawingEvents = false;
        RenderEventParticipants();
    }

    /// <summary>Owner 2026-12-09: a second click on the selected row deselects it and hides the members table again.</summary>
    private void EventGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (EventGrid.SelectedItem is not EventView selected) return;
        DependencyObject? source = e.OriginalSource as DependencyObject;
        while (source != null && source is not DataGridRow)
            source = VisualTreeHelper.GetParent(source);
        if (source is not DataGridRow row || !ReferenceEquals(row.Item, selected)) return;
        EventGrid.SelectedItem = null;
        _pickedEventId = null;
        RenderEventParticipants();
        e.Handled = true;
    }

    private EventView? PickedEvent => _shownEvents.FirstOrDefault(view => view.Id == _pickedEventId);

    private void RenderRealmEvents()
    {
        if (EventGrid == null) return;
        string realm = EventRealm.SelectedItem?.ToString() ?? "All realms";
        string kind = EventKind.SelectedItem?.ToString() ?? "All events";
        string search = EventSearch.Text.Trim();
        HashSet<string> matches = _rvrWorld?.Participants?.Where(p => p.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.EventId).ToHashSet() ?? [];
        _shownEvents = EventObjectives().Where(o => !o.IsProtectedPortal &&
                !o.Kind.Equals("Relic", StringComparison.OrdinalIgnoreCase) &&
                (EventActiveOnly.IsChecked != true || o.IsActiveEvent) &&
                (realm == "All realms" || o.Owner == realm || o.Forces.Contains(realm, StringComparison.OrdinalIgnoreCase)) &&
                (kind == "All events" || o.Kind == kind) &&
                (search.Length == 0 || $"{o.Name} {o.Location} {o.State}".Contains(search, StringComparison.OrdinalIgnoreCase) || matches.Contains(o.Id)))
            .Select(o => new EventView(o, EventElapsedMilliseconds))
            .OrderBy(view => view.TypeOrder)
            .ThenByDescending(view => view.IsActive)
            .ThenBy(view => view.Owner)
            .ThenBy(view => view.Name)
            .ToList();
        _redrawingEvents = true;
        var view = new ListCollectionView(_shownEvents);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(EventView.TypeGroup)));
        view.SortDescriptions.Add(new SortDescription(nameof(EventView.TypeOrder), ListSortDirection.Ascending));
        view.SortDescriptions.Add(new SortDescription(nameof(EventView.IsActive), ListSortDirection.Descending));
        view.SortDescriptions.Add(new SortDescription(nameof(EventView.Owner), ListSortDirection.Ascending));
        view.SortDescriptions.Add(new SortDescription(nameof(EventView.Name), ListSortDirection.Ascending));
        SetGridItems(EventGrid, view);
        foreach (DataGrid grid in EventGrids)
            grid.SelectedItem = grid.Items.OfType<EventView>().FirstOrDefault(view => view.Id == _pickedEventId);
        _redrawingEvents = false;

        RenderEventParticipants();
    }

    private void RenderEventParticipants()
    {
        if (EventMembers == null) return;
        EventView? selected = PickedEvent;
        bool hasSelection = selected != null;
        EventMembers.Visibility = hasSelection ? Visibility.Visible : Visibility.Collapsed;
        EventGridRow.Height = hasSelection ? new GridLength(60, GridUnitType.Star) : new GridLength(1, GridUnitType.Star);
        EventMembersRow.Height = hasSelection ? new GridLength(40, GridUnitType.Star) : new GridLength(0);
        SetGridItems(EventMembers, _rvrWorld?.Participants?.Where(p => p.EventId == selected?.Id)
            .OrderBy(p => p.Realm).ThenBy(p => p.GroupId).ThenBy(p => p.Name).ToList());
        bool enabled = !_eventRequestPending && _rvrServerRunning && selected?.Objective.IsCatalogOnly == false &&
                       selected.Objective.Kind != "Relic" && !string.IsNullOrEmpty(selected.Id);
        EventStartButton.IsEnabled = enabled;
        EventResetButton.IsEnabled = enabled;
        // Stop event: running expeditions (forced or automatic) and, owner 2026-12-08, a running relic raid.
        EventStopButton.IsEnabled = enabled &&
                                    RelicRaidStatus.CanStop(selected!.Objective.Kind, selected.Objective.State, selected.Objective.IsActiveEvent);
    }

    private async Task SendEventCommandAsync(string action)
    {
        if (_eventRequestPending || !_rvrServerRunning || PickedEvent is not EventView view ||
            view.Objective.IsCatalogOnly || string.IsNullOrEmpty(view.Id))
            return;
        RvrObjective target = view.Objective;
        // Owner 2026-12-11 (dragon raid plan, C7): a dragon row starts the dragon raid of the dragon's own realm, as a test.
        if (action == "start" && target.Kind == "Dragon" && MessageBox.Show(this,
                $"Start a dragon raid (test) on {target.Name}? The High King's call is skipped, and {target.Owner} hunts its own dragon whatever realm acts.\n\n" +
                "The raid reserves its whole army (the dragon attackers of the Options tab) out of whole level-50 groups, the King's first; their tasks are dropped. " +
                "The army musters at the realm's inland hub, marches before the lair and attacks when the dragon has landed. " +
                "Only one raid runs on the server at a time. It ends when the dragon dies, when the army is wiped out or late, or with STOP EVENT.",
                "Start a dragon raid (test)", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (action == "start" && target.Kind is "Epic dungeon" or "Neutral raid" && MessageBox.Show(this,
                "Force this expedition? This requires 300 available level-50 autonomous bots and reassigns their ordinary tasks. Bots already assigned or reserved for another expedition or siege are protected. Departure requires 200 individually present bots; late arrivals join directly.\n\n" +
                "The closest available bots are chosen first. Everyone travels to a safe service hub together, then formed parties advance to the encounter. The attack starts as soon as 200 have arrived (and a dragon has landed). A forced expedition has no time limit: it runs until the encounter is defeated or you press STOP EVENT.\n\n" +
                "A forced expedition may run alongside another event in this realm, but cannot duplicate the same encounter. This explicit order can override the Bot Goals Setting percentages for its participants. Players, companions and mixed-level parties are excluded.",
                "Force level-50 realm expedition", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (action == "start" && target.Kind == "Relic keep" && MessageBox.Show(this,
                $"Start a relic raid (test) on {target.Name}? The acting realm's High King call is skipped: {target.Name}'s own relic becomes the target.\n\n" +
                "The raid reserves its whole army (the relic raid attackers of the Options tab) out of whole level-50 groups, the King's first; their tasks are dropped. " +
                "Only one raid runs on the server at a time. It ends when the relic is mounted at home or lost, when a deadline passes, or with STOP EVENT.",
                "Start a relic raid (test)", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (action == "stop" && MessageBox.Show(this,
                target.Kind == "Relic keep"
                    ? $"Stop the relic raid on {target.Name} now? It ends as failed and its groups are released to their own goals. No wait is set, so a new raid can start at once. A relic already taken stays with its carrier."
                    : target.Kind == "Dragon"
                    ? $"Stop the dragon raid on {target.Name} now? It ends as failed and its groups are released to their own goals. No wait is set, so a new raid can start at once."
                    : $"Stop the {target.Name} expedition now? The bots stop and return to their own goals. No cooldown is set, so it can be started again.",
                "Stop event", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (action == "reset-cooldown" && MessageBox.Show(this,
                "Reset this event's cooldown? Monsters might not have respawned yet. This does not respawn monsters or reset an active battle.",
                "Reset event cooldown", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        _eventRequestPending = true;
        RenderEventParticipants();
        ShowEventStatus("Sending request…", null);
        try
        {
            (bool? success, string message) = await RealmEventCommands.SendAsync(_install, action, target.Id,
                EventActingRealm.SelectedIndex + 1, action is "reset-cooldown" or "stop", () => !IsLoaded);
            if (!IsLoaded) return;
            ShowEventStatus(success switch { true => "Applied: " + message, false => "Not applied: " + message, _ => message }, success);
            if (success != null) RefreshRvrSnapshot();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ShowEventStatus("Could not send request: " + exception.Message, false);
        }
        finally
        {
            _eventRequestPending = false;
            if (IsLoaded) RenderEventParticipants();
        }
    }
}
