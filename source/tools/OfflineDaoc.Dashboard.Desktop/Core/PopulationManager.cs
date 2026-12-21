using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Linq;
using System.Threading;
using OfflineDaoc.Launcher;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// The dashboard's automatic population loop. It creates level-1 bots in the 1–14 band and enforces
/// the 36–49 and 50 caps by writing only the desired parking state; the server executes Park/Resume
/// and owns Effective/Pausable. It never deletes a character.
/// </summary>
public sealed class PopulationManager
{
    private readonly Install _install;
    private readonly RosterAdmin _roster;
    private readonly PopulationParkingStore _parking;
    private readonly Func<bool> _serverReady;
    private readonly Action<string>? _status;
    private readonly Action? _changed;
    private PopulationSettings _settings;
    private Timer? _creationTimer;
    private Timer? _capTimer;
    private int _creationRunning;
    private int _capRunning;
    private readonly object _databaseGate = new();
    private Dictionary<long, BandMember> _lastBandMembers = new();

    private sealed record BandMember(int Realm, PopulationBand Band,
        BotCharacterGenerator.Role Role, bool WasActive);

    internal PopulationManager(Install install, RosterAdmin roster, PopulationSettings settings,
        Func<bool>? serverReady = null, Action<string>? status = null, Action? changed = null)
    {
        _install = install;
        _roster = roster;
        _settings = settings.Clamped();
        _parking = new PopulationParkingStore(install.Database);
        _serverReady = serverReady ?? (() => true);
        _status = status;
        _changed = changed;
    }

    public void Start()
    {
        Stop();
        if (!_settings.Enabled) return;
        if (_settings.TargetPerRealm > 0)
        {
            TimeSpan period = TimeSpan.FromMinutes(_settings.CreationMinutes);
            _creationTimer = new Timer(_ => RunCreationCycle(), null, TimeSpan.FromSeconds(30), period);
        }

        _capTimer = new Timer(_ => RunCapCycle(), null, TimeSpan.FromSeconds(30),
            TimeSpan.FromMinutes(_settings.CapMinutes));
    }

    public void Stop()
    {
        _creationTimer?.Dispose();
        _creationTimer = null;
        _capTimer?.Dispose();
        _capTimer = null;
    }

    public void UpdateSettings(PopulationSettings settings)
    {
        _settings = settings.Clamped();
        Start();
    }

    private void RunCreationCycle()
    {
        if (Interlocked.Exchange(ref _creationRunning, 1) != 0) return;
        try
        {
            lock (_databaseGate)
                CreateIfNeeded();
        }
        catch (Exception exception)
        {
            _status?.Invoke($"Auto population failed: {exception.Message}");
        }
        finally
        {
            Volatile.Write(ref _creationRunning, 0);
        }
    }

    private void RunCapCycle()
    {
        if (Interlocked.Exchange(ref _capRunning, 1) != 0) return;
        try
        {
            lock (_databaseGate)
                ReconcileCaps();
        }
        catch (Exception exception)
        {
            _status?.Invoke($"Auto population cap failed: {exception.Message}");
        }
        finally
        {
            Volatile.Write(ref _capRunning, 0);
        }
    }

    private void CreateIfNeeded()
    {
        PopulationSettings settings = _settings;
        if (!settings.Enabled) return;
        DeleteExcessParked(settings);
        if (settings.TargetPerRealm <= 0) return;

        int total = Count("SELECT COUNT(*) FROM offline_world_bots WHERE IsRetired=0");
        int created = 0;
        for (int realm = 1; realm <= 3; realm++)
        {
            (int current, int stealth) = CountBand(realm);
            int batch = NextCreation(current, settings.TargetPerRealm, settings.CreationBatch, total, settings.TotalCap);
            if (batch <= 0)
            {
                _status?.Invoke(current >= settings.TargetPerRealm
                    ? $"{RealmName(realm)} 1–14 normal: {current}/{settings.TargetPerRealm} (+{stealth} stealth), nothing to create."
                    : $"Auto population: the total database cap of {settings.TotalCap:N0} bots was reached.");
                continue;
            }

            IReadOnlyList<BotCharacterGenerator.Identity> identities = _roster.GenerateBalancedBatch(realm, batch, 1);
            int addedStealth = identities.Count - batch;
            created += identities.Count;
            total += identities.Count;
            _status?.Invoke($"{RealmName(realm)} 1–14 normal: {current}/{settings.TargetPerRealm} (+{stealth} stealth), " +
                            $"created {batch} normal and {addedStealth} stealth.");
        }

        if (created > 0) _changed?.Invoke();
    }

    /// <summary>
    /// Owner 2026-12-21: at each creation cycle, the parked bots beyond the per-realm, per-band maximum are deleted
    /// (PopulationPlan.ChooseExcessParked) with the dashboard's ordinary deletion: retired and queued for the server.
    /// </summary>
    private void DeleteExcessParked(PopulationSettings settings)
    {
        if (!_serverReady()) return;
        IReadOnlyList<PopulationBotState> states = _parking.ReadStates();
        if (!_parking.ParkingTableExists) return;
        var deleted = new List<string>();
        int failed = 0;
        foreach (int realm in new[] { 1, 2, 3 })
            foreach (PopulationBand band in new[] { PopulationBand.Levels36To49, PopulationBand.Level50 })
            {
                IReadOnlyList<PopulationBotState> excess =
                    PopulationPlan.ChooseExcessParked(states, realm, band, settings.MaxParkedPerBand);
                int count = 0;
                foreach (PopulationBotState bot in excess)
                {
                    try
                    {
                        _roster.DeleteBot(bot.BotId);
                        count++;
                    }
                    catch (Exception)
                    {
                        failed++;
                    }
                }
                if (count > 0)
                    deleted.Add($"{RealmName(realm)} {(band == PopulationBand.Levels36To49 ? "36–49" : "50")}: {count}");
            }
        if (deleted.Count == 0 && failed == 0) return;
        string message = $"Auto population: deleted parked bots over {settings.MaxParkedPerBand} per realm and band" +
                         (deleted.Count > 0 ? " (" + string.Join(", ", deleted) + ")" : "") +
                         (failed > 0 ? $"; {failed} could not be deleted" : "") + ".";
        _status?.Invoke(message);
        _changed?.Invoke();
    }

    private void ReconcileCaps()
    {
        PopulationSettings settings = _settings;
        if (!settings.Enabled) return;
        if (!_serverReady()) return;

        IReadOnlyList<PopulationBotState> states = _parking.ReadStates();
        if (!_parking.ParkingTableExists)
        {
            _status?.Invoke("Auto population cap: parking table missing; install the updated server first.");
            return;
        }

        DateTime nowUtc = DateTime.UtcNow;
        var current = new Dictionary<long, BandMember>();
        foreach (PopulationBotState state in states)
        {
            if (state.Band == PopulationBand.None) continue;
            current[state.BotId] = new BandMember(state.Realm, state.Band, state.PrimaryRole,
                PopulationPlan.IsActive(state));
        }

        var desired = states.ToDictionary(state => state.BotId, state => state);
        bool firstSnapshot = _lastBandMembers.Count == 0;
        var entrants = new Dictionary<(int Realm, PopulationBand Band), List<PopulationBotState>>();
        if (!firstSnapshot)
        {
            foreach (PopulationBotState state in states)
            {
                if (state.Band == PopulationBand.None) continue;
                if (!_lastBandMembers.TryGetValue(state.BotId, out BandMember? previous) ||
                    previous.Band != state.Band)
                    AddEntrant(entrants, state);
            }
        }

        var actions = new List<PopulationAction>();
        var slips = new List<string>();
        foreach (int realm in new[] { 1, 2, 3 })
            foreach (PopulationBand band in new[] { PopulationBand.Levels36To49, PopulationBand.Level50 })
            {
                int cap = band == PopulationBand.Levels36To49 ? settings.Cap36To49 : settings.Cap50;
                string label = $"{RealmName(realm)} {(band == PopulationBand.Levels36To49 ? "36–49" : "50")}";
                IEnumerable<PopulationBotState> BandBots() =>
                    desired.Values.Where(state => state.Realm == realm && state.Band == band);
                int active = BandBots().Count(PopulationPlan.IsActive);
                bool slipped = false;

                if (active > cap)
                {
                    if (entrants.TryGetValue((realm, band), out List<PopulationBotState>? arrived))
                    {
                        for (int index = 0; index < arrived.Count && active > cap; index++)
                        {
                            PopulationBotState snapshot = arrived[index];
                            if (!desired.TryGetValue(snapshot.BotId, out PopulationBotState? entrant) ||
                                !PopulationPlan.IsActive(entrant)) continue;
                            PopulationAction? action = PopulationPlan.DecideNewEntrant(entrant, BandBots(),
                                nowUtc, label);
                            if (action == null || !ApplyAction(action, desired, current, ref active))
                            {
                                slipped = true;
                                slips.Add($"{label}: cap slips (new entrant grouped or not safely pausable)");
                                // Do not remember these entrants as settled: the next five-minute
                                // cycle must retry them, not park a different role in their place.
                                for (int pending = index; pending < arrived.Count; pending++)
                                    current.Remove(arrived[pending].BotId);
                                break;
                            }

                            actions.Add(action);
                        }
                    }
                }

                if (!slipped)
                {
                    PopulationBandResult result = PopulationPlan.ReconcileBand(realm, band, cap,
                        BandBots().ToList(), nowUtc, label);
                    foreach (PopulationAction action in result.Actions)
                        if (ApplyAction(action, desired, current, ref active))
                            actions.Add(action);
                    if (result.Slip != null) slips.Add($"{label}: {result.Slip}");
                }
            }

        int parked = 0, resumed = 0;
        foreach (PopulationAction action in actions)
        {
            bool park = action.Kind == PopulationActionKind.Park;
            if (!_parking.SetDesired(action.BotId, park, action.Reason))
            {
                slips.Add($"could not write the parking state of bot {action.BotId}");
                continue;
            }

            _parking.QueueCommand(action.BotId, park ? "Park" : "Resume");
            if (park) parked++;
            else resumed++;
        }

        // A desired state can be older than this cycle (for example a bot that was not pausable
        // when selected, or a pending resume after a server restart). Retry the command when safe.
        foreach (PopulationBotState state in desired.Values)
        {
            if (PopulationPlan.IsParked(state.Desired))
            {
                if (state.IsOnline && PopulationPlan.IsPausable(state) &&
                    !PopulationPlan.IsProtectedFromParking(state, nowUtc))
                    _parking.QueueCommand(state.BotId, "Park");
            }
            else if (PopulationPlan.IsResumeReason(state.DesiredReason) &&
                     (string.Equals(state.Effective, PopulationPlan.PendingState, StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(state.Effective, PopulationPlan.ParkedState, StringComparison.OrdinalIgnoreCase)))
            {
                _parking.QueueCommand(state.BotId, "Resume");
            }
        }

        _lastBandMembers = current;
        if (parked + resumed > 0) _changed?.Invoke();
        if (parked + resumed > 0 || slips.Count > 0)
        {
            string message = $"Auto population cap: parked {parked}, resumed {resumed}.";
            if (slips.Count > 0) message += " " + string.Join(" · ", slips);
            _status?.Invoke(message);
        }
    }

    /// <summary>Applies one planned action to the in-memory snapshot and keeps the per-band count exact.</summary>
    private static bool ApplyAction(PopulationAction action, Dictionary<long, PopulationBotState> desired,
        Dictionary<long, BandMember> current, ref int active)
    {
        if (!desired.TryGetValue(action.BotId, out PopulationBotState? state)) return false;
        if (action.Kind == PopulationActionKind.Park)
        {
            if (!PopulationPlan.IsActive(state)) return false;
            desired[action.BotId] = state with
            {
                Desired = PopulationPlan.ParkedState,
                DesiredReason = action.Reason,
            };
            active--;
        }
        else
        {
            if (!PopulationPlan.IsParked(state.Desired)) return false;
            desired[action.BotId] = state with
            {
                Desired = PopulationPlan.ActiveState,
                DesiredReason = "Auto resume",
            };
            active++;
        }

        if (current.TryGetValue(action.BotId, out BandMember? member))
            current[action.BotId] = member with { WasActive = action.Kind == PopulationActionKind.Resume };
        return true;
    }

    private static void AddEntrant(Dictionary<(int Realm, PopulationBand Band), List<PopulationBotState>> entrants,
        PopulationBotState state)
    {
        var key = (state.Realm, state.Band);
        if (!entrants.TryGetValue(key, out List<PopulationBotState>? list))
        {
            list = [];
            entrants[key] = list;
        }

        list.Add(state);
    }

    /// <summary>The exact batch for one realm: the deficit, the batch ceiling and the remaining database room.</summary>
    public static int NextCreation(int current, int target, int batch, int total, int totalCap) =>
        PopulationPlan.NextCreation(current, target, batch, total, totalCap);

    private (int Normal, int Stealth) CountBand(int realm)
    {
        using SQLiteConnection connection = Sql.OpenReadOnly(_install.Database);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT ClassId, COUNT(*) FROM offline_world_bots " +
                              "WHERE IsRetired=0 AND Realm=@realm AND Level BETWEEN 1 AND 14 GROUP BY ClassId";
        command.Parameters.AddWithValue("@realm", realm);
        var counts = new List<(int ClassId, int Count)>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read()) counts.Add((reader.GetInt32(0), reader.GetInt32(1)));
        }

        return PopulationPlan.SplitBand(counts);
    }

    private int Count(string sql)
    {
        using SQLiteConnection connection = Sql.OpenReadOnly(_install.Database);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static string RealmName(int realm) => realm switch
    {
        1 => "Albion",
        2 => "Midgard",
        3 => "Hibernia",
        _ => "Unknown",
    };
}
