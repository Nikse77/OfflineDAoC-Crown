using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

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
    public string Owner => Objective.Owner;
    public string State => Objective.State;
    public string Location => Objective.Location;
    public string Forces => Objective.Forces;
    public string Carrier => Objective.Carrier;
    public long CooldownMilliseconds => Objective.CooldownMilliseconds;
    public long PhaseRemainingMilliseconds => Objective.PhaseRemainingMilliseconds;

    public string StatusKind =>
        Objective.State.Contains("rally", StringComparison.OrdinalIgnoreCase) ? "Rally"
        : Objective.State.StartsWith("SIEGE", StringComparison.OrdinalIgnoreCase) ||
          Objective.State.StartsWith("DROPPED", StringComparison.OrdinalIgnoreCase) ||
          Objective.State.StartsWith("RAID", StringComparison.OrdinalIgnoreCase) ? "Battle"
        : Objective.State.StartsWith("ESCORT", StringComparison.OrdinalIgnoreCase) ||
          Objective.State.StartsWith("INTERCEPT", StringComparison.OrdinalIgnoreCase) ? "Carrier" : "";

    public string CooldownText => Objective.IsCatalogOnly ? "Unknown"
        : Objective.CooldownMilliseconds > 0 ? $"{Math.Ceiling(Objective.CooldownMilliseconds / 60000d)} min"
        : Objective.State == "Encounter unavailable" ? "Not ready"
        : Objective.Kind == "Relic" || Objective.State.StartsWith("RAID") || Objective.State.StartsWith("SIEGE") ||
          Objective.State.Contains("rally", StringComparison.OrdinalIgnoreCase) ? "—" : "Ready";

    // Forced expeditions publish -1: they have no clock and run until stopped.
    public string StageText => Objective.PhaseRemainingMilliseconds < 0
        ? $"{Objective.Phase} (no time limit)"
        : Text.FormatEventTimer(Objective.Phase, Math.Max(0, Objective.PhaseRemainingMilliseconds - _elapsedMilliseconds()));

    public void TickClock() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StageText)));
}

/// <summary>The "Realm Events" tab: keeps, relics and raids, their readiness, their members and the event commands.</summary>
public partial class MainWindow
{
    private List<EventView> _shownEvents = [];
    private bool _eventRequestPending;

    private void SetUpEvents()
    {
        EventRealm.ItemsSource = new[] { "All realms", "Albion", "Midgard", "Hibernia" };
        EventKind.ItemsSource = new[] { "All events", "Keep", "Relic keep", "Relic", "Dragon", "Epic dungeon", "Neutral raid" };
        EventActingRealm.ItemsSource = new[] { "Albion", "Midgard", "Hibernia" };
        EventRealm.SelectedIndex = EventKind.SelectedIndex = EventActingRealm.SelectedIndex = 0;
        EventRealm.SelectionChanged += (_, _) => RenderRealmEvents();
        EventKind.SelectionChanged += (_, _) => RenderRealmEvents();
        EventSearch.TextChanged += (_, _) => RenderRealmEvents();
        EventActiveOnly.Click += (_, _) => RenderRealmEvents();
        EventGrid.SelectionChanged += (_, _) => RenderEventParticipants();
        EventStartButton.Click += async (_, _) => await SendEventCommandAsync("start");
        EventResetButton.Click += async (_, _) => await SendEventCommandAsync("reset-cooldown");
        EventStopButton.Click += async (_, _) => await SendEventCommandAsync("stop");
        EventStartButton.IsEnabled = EventResetButton.IsEnabled = EventStopButton.IsEnabled = false;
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

    private void RenderRealmEvents()
    {
        if (EventGrid == null) return;
        string? selected = (EventGrid.SelectedItem as EventView)?.Id;
        string realm = EventRealm.SelectedItem?.ToString() ?? "All realms";
        string kind = EventKind.SelectedItem?.ToString() ?? "All events";
        string search = EventSearch.Text.Trim();
        HashSet<string> matches = _rvrWorld?.Participants?.Where(p => p.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.EventId).ToHashSet() ?? [];
        _shownEvents = EventObjectives().Where(o => !o.IsProtectedPortal &&
                (EventActiveOnly.IsChecked != true || o.IsActiveEvent) &&
                (realm == "All realms" || o.Owner == realm || o.Forces.Contains(realm, StringComparison.OrdinalIgnoreCase)) &&
                (kind == "All events" || o.Kind == kind) &&
                (search.Length == 0 || $"{o.Name} {o.Location} {o.State}".Contains(search, StringComparison.OrdinalIgnoreCase) || matches.Contains(o.Id)))
            .OrderByDescending(o => o.State.StartsWith("RAID") || o.State.StartsWith("SIEGE") || o.State.StartsWith("ESCORT") || o.State.StartsWith("DROPPED"))
            .ThenBy(o => o.Owner).ThenBy(o => o.Kind).ThenBy(o => o.Name)
            .Select(o => new EventView(o, EventElapsedMilliseconds))
            .ToList();
        SetGridItems(EventGrid, _shownEvents);
        if (!string.IsNullOrEmpty(selected))
        {
            EventView? again = _shownEvents.FirstOrDefault(view => view.Id == selected);
            if (again != null) EventGrid.SelectedItem = again;
        }

        RenderEventParticipants();
    }

    private void RenderEventParticipants()
    {
        if (EventMembers == null) return;
        var selected = EventGrid.SelectedItem as EventView;
        SetGridItems(EventMembers, _rvrWorld?.Participants?.Where(p => p.EventId == selected?.Id)
            .OrderBy(p => p.Realm).ThenBy(p => p.GroupId).ThenBy(p => p.Name).ToList());
        bool enabled = !_eventRequestPending && _rvrServerRunning && selected?.Objective.IsCatalogOnly == false &&
                       selected.Objective.Kind != "Relic" && !string.IsNullOrEmpty(selected.Id);
        EventStartButton.IsEnabled = enabled;
        EventResetButton.IsEnabled = enabled;
        // Stop event: dragon and epic dungeon expeditions that are running (forced or automatic).
        EventStopButton.IsEnabled = enabled && selected!.Objective.IsActiveEvent &&
                                    selected.Objective.Kind is "Dragon" or "Epic dungeon" or "Neutral raid";
    }

    private sealed record EventCommandResult(string Id, bool Success, string Message, DateTime UpdatedUtc);

    private async Task SendEventCommandAsync(string action)
    {
        if (_eventRequestPending || !_rvrServerRunning || EventGrid.SelectedItem is not EventView view ||
            view.Objective.IsCatalogOnly || string.IsNullOrEmpty(view.Id))
            return;
        RvrObjective target = view.Objective;
        if (action == "start" && target.Kind is "Dragon" or "Epic dungeon" or "Neutral raid" && MessageBox.Show(this,
                "Force this expedition? This requires 300 available level-50 autonomous bots and reassigns their ordinary tasks. Bots already assigned or reserved for another expedition or siege are protected. Departure requires 200 individually present bots; late arrivals join directly.\n\n" +
                "The closest available bots are chosen first. Everyone travels to a safe service hub together, then formed parties advance to the encounter. The attack starts as soon as 200 have arrived (and a dragon has landed). A forced expedition has no time limit: it runs until the encounter is defeated or you press STOP EVENT.\n\n" +
                "A forced expedition may run alongside another event in this realm, but cannot duplicate the same encounter. This explicit order can override the Bot Goals Setting percentages for its participants. Players, companions and mixed-level parties are excluded.",
                "Force level-50 realm expedition", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (action == "stop" && MessageBox.Show(this,
                $"Stop the {target.Name} expedition now? The bots stop and return to their own goals. No cooldown is set, so it can be started again.",
                "Stop event", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (action == "reset-cooldown" && MessageBox.Show(this,
                "Reset this event's cooldown? Monsters might not have respawned yet. This does not respawn monsters or reset an active battle.",
                "Reset event cooldown", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        _eventRequestPending = true;
        RenderEventParticipants();
        string id = Guid.NewGuid().ToString();
        EventStatus.Text = "Sending request…";
        try
        {
            string requestPath = Path.Combine(_install.ServerDirectory, "realm-events.request.json");
            string json = JsonSerializer.Serialize(new
            {
                Id = id, Action = action, TargetId = target.Id, Realm = EventActingRealm.SelectedIndex + 1,
                CreatedUtc = DateTime.UtcNow, Confirmed = action is "reset-cooldown" or "stop",
            });
            await File.WriteAllTextAsync(requestPath + ".tmp", json);
            File.Move(requestPath + ".tmp", requestPath, true);
            for (int attempt = 0; attempt < 40; attempt++)
            {
                await Task.Delay(250);
                if (!IsLoaded) return;
                string resultPath = Path.Combine(_install.ServerDirectory, "realm-events.result.json");
                try
                {
                    if (!File.Exists(resultPath) || new FileInfo(resultPath).Length > 8192) continue;
                    var result = JsonSerializer.Deserialize<EventCommandResult>(await File.ReadAllTextAsync(resultPath));
                    if (result?.Id != id) continue;
                    EventStatus.Text = (result.Success ? "Applied: " : "Not applied: ") + result.Message;
                    _nextRvrSnapshotRefreshUtc = DateTime.MinValue;
                    RefreshRvrSnapshotIfDue();
                    return;
                }
                catch (IOException) { }
                catch (JsonException) { }
            }

            EventStatus.Text = "No acknowledgment yet. The request may still be processed; refresh before retrying.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            EventStatus.Text = "Could not send request: " + exception.Message;
        }
        finally
        {
            _eventRequestPending = false;
            if (IsLoaded) RenderEventParticipants();
        }
    }
}
