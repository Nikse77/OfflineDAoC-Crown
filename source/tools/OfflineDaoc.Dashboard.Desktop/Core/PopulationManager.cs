using System;
using System.Data.SQLite;
using System.Threading;
using OfflineDaoc.Launcher;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// The dashboard's level-1 creation loop. It creates until the 1–14 band reaches the configured
/// target, at most one batch per realm per cycle, and never creates above the total database cap.
/// The server picks the new rows up without a restart; the parking/cap loops are a later phase.
/// </summary>
public sealed class PopulationManager
{
    private readonly Install _install;
    private readonly RosterAdmin _roster;
    private readonly Action<string>? _status;
    private readonly Action? _created;
    private PopulationSettings _settings;
    private Timer? _timer;
    private int _running;

    internal PopulationManager(Install install, RosterAdmin roster, PopulationSettings settings,
        Action<string>? status = null, Action? created = null)
    {
        _install = install;
        _roster = roster;
        _settings = settings.Clamped();
        _status = status;
        _created = created;
    }

    public void Start()
    {
        Stop();
        if (!_settings.Enabled || _settings.TargetPerRealm <= 0) return;
        TimeSpan period = TimeSpan.FromMinutes(_settings.CreationMinutes);
        _timer = new Timer(_ => RunCycle(), null, TimeSpan.FromSeconds(30), period);
    }

    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    public void UpdateSettings(PopulationSettings settings)
    {
        _settings = settings.Clamped();
        Start();
    }

    private void RunCycle()
    {
        if (Interlocked.Exchange(ref _running, 1) != 0) return;
        try
        {
            CreateIfNeeded();
        }
        catch (Exception exception)
        {
            _status?.Invoke($"Auto population failed: {exception.Message}");
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    private void CreateIfNeeded()
    {
        PopulationSettings settings = _settings;
        if (!settings.Enabled || settings.TargetPerRealm <= 0) return;

        int total = Count("SELECT COUNT(*) FROM offline_world_bots WHERE IsRetired=0");
        int created = 0;
        for (int realm = 1; realm <= 3; realm++)
        {
            int current = CountBand(realm);
            int batch = NextCreation(current, settings.TargetPerRealm, settings.CreationBatch, total, settings.TotalCap);
            if (batch <= 0)
            {
                _status?.Invoke(current >= settings.TargetPerRealm
                    ? $"{RealmName(realm)} 1–14: {current}/{settings.TargetPerRealm}, nothing to create."
                    : $"Auto population: the total database cap of {settings.TotalCap:N0} bots was reached.");
                continue;
            }

            IReadOnlyList<BotCharacterGenerator.Identity> identities = _roster.GenerateBalancedBatch(realm, batch, 1);
            created += identities.Count;
            total += identities.Count;
            _status?.Invoke($"{RealmName(realm)} 1–14: {current}/{settings.TargetPerRealm}, created {identities.Count}.");
        }

        if (created > 0) _created?.Invoke();
    }

    /// <summary>The exact batch for one realm: the deficit, the batch ceiling and the remaining database room.</summary>
    public static int NextCreation(int current, int target, int batch, int total, int totalCap) =>
        PopulationPlan.NextCreation(current, target, batch, total, totalCap);

    private int CountBand(int realm)
    {
        using SQLiteConnection connection = Sql.OpenReadOnly(_install.Database);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM offline_world_bots WHERE IsRetired=0 AND Realm=@realm AND Level BETWEEN 1 AND 14";
        command.Parameters.AddWithValue("@realm", realm);
        return Convert.ToInt32(command.ExecuteScalar());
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
