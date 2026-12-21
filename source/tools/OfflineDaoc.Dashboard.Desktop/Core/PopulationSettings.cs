using System;
using System.Data.SQLite;
using System.Globalization;
using System.IO;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// Dashboard-owned automatic population parameters. Like ServerSettings, it can be saved only
/// while the server is fully stopped; the server never reads this table.
/// </summary>
public sealed class PopulationSettings
{
    public const int DefaultTargetPerRealm = 40;
    public const int DefaultCap36To49 = 80;
    public const int DefaultCap50 = 302;
    public const int DefaultTotalCap = 50_000;
    public const int DefaultCreationMinutes = 30;
    public const int DefaultCreationBatch = 8;
    public const int DefaultCapMinutes = 5;
    public const int DefaultMaxParkedPerBand = 50;

    public bool Enabled { get; set; } = true;
    public int TargetPerRealm { get; set; } = DefaultTargetPerRealm;
    public int Cap36To49 { get; set; } = DefaultCap36To49;
    public int Cap50 { get; set; } = DefaultCap50;
    public int TotalCap { get; set; } = DefaultTotalCap;
    public int CreationMinutes { get; set; } = DefaultCreationMinutes;
    public int CreationBatch { get; set; } = DefaultCreationBatch;
    public int CapMinutes { get; set; } = DefaultCapMinutes;
    /// <summary>Owner 2026-12-21: parked bots kept per realm in each capped band; the rest are deleted at each creation cycle.</summary>
    public int MaxParkedPerBand { get; set; } = DefaultMaxParkedPerBand;

    public PopulationSettings Clamped() => new()
    {
        Enabled = Enabled,
        TargetPerRealm = Math.Clamp(TargetPerRealm, 0, 1000),
        Cap36To49 = Math.Clamp(Cap36To49, 0, 10_000),
        Cap50 = Math.Clamp(Cap50, 0, 10_000),
        TotalCap = Math.Clamp(TotalCap, 0, 1_000_000),
        CreationMinutes = Math.Clamp(CreationMinutes, 1, 1440),
        CreationBatch = Math.Clamp(CreationBatch, 1, 80),
        CapMinutes = Math.Clamp(CapMinutes, 1, 60),
        MaxParkedPerBand = Math.Clamp(MaxParkedPerBand, 0, 10_000),
    };

    public static PopulationSettings Load(string database)
    {
        var defaults = new PopulationSettings();
        if (!File.Exists(database)) return defaults;
        using SQLiteConnection connection = Sql.OpenReadOnly(database);
        if (!Sql.TableExists(connection, "offline_local_options")) return defaults;
        return new PopulationSettings
        {
            Enabled = ReadBool(connection, "AutoPopulationEnabled", defaults.Enabled),
            TargetPerRealm = ReadInt(connection, "AutoPopulationTarget", defaults.TargetPerRealm),
            Cap36To49 = ReadInt(connection, "AutoPopulationCap36To49", defaults.Cap36To49),
            Cap50 = ReadInt(connection, "AutoPopulationCap50", defaults.Cap50),
            TotalCap = ReadInt(connection, "AutoPopulationTotalCap", defaults.TotalCap),
            CreationMinutes = ReadInt(connection, "AutoPopulationCreationMinutes", defaults.CreationMinutes),
            CreationBatch = ReadInt(connection, "AutoPopulationCreationBatch", defaults.CreationBatch),
            CapMinutes = ReadInt(connection, "AutoPopulationCapMinutes", defaults.CapMinutes),
            MaxParkedPerBand = ReadInt(connection, "AutoPopulationMaxParked", defaults.MaxParkedPerBand),
        }.Clamped();
    }

    public void Save(string database, Func<bool> serverStopped)
    {
        if (!serverStopped())
            throw new InvalidOperationException("Stop the server before saving the auto population settings.");

        PopulationSettings values = Clamped();
        using SQLiteConnection connection = Sql.OpenWritable(database);
        using (var busy = connection.CreateCommand())
        {
            busy.CommandText = "PRAGMA busy_timeout=10000;";
            busy.ExecuteNonQuery();
        }

        using SQLiteTransaction transaction = connection.BeginTransaction();
        using (var create = connection.CreateCommand())
        {
            create.Transaction = transaction;
            create.CommandText = "CREATE TABLE IF NOT EXISTS offline_local_options (Key TEXT PRIMARY KEY, Value TEXT NOT NULL)";
            create.ExecuteNonQuery();
        }

        Write(connection, transaction, "AutoPopulationEnabled", values.Enabled ? "true" : "false");
        Write(connection, transaction, "AutoPopulationTarget", values.TargetPerRealm.ToString(CultureInfo.InvariantCulture));
        Write(connection, transaction, "AutoPopulationCap36To49", values.Cap36To49.ToString(CultureInfo.InvariantCulture));
        Write(connection, transaction, "AutoPopulationCap50", values.Cap50.ToString(CultureInfo.InvariantCulture));
        Write(connection, transaction, "AutoPopulationTotalCap", values.TotalCap.ToString(CultureInfo.InvariantCulture));
        Write(connection, transaction, "AutoPopulationCreationMinutes", values.CreationMinutes.ToString(CultureInfo.InvariantCulture));
        Write(connection, transaction, "AutoPopulationCreationBatch", values.CreationBatch.ToString(CultureInfo.InvariantCulture));
        Write(connection, transaction, "AutoPopulationCapMinutes", values.CapMinutes.ToString(CultureInfo.InvariantCulture));
        Write(connection, transaction, "AutoPopulationMaxParked", values.MaxParkedPerBand.ToString(CultureInfo.InvariantCulture));

        if (!serverStopped())
        {
            transaction.Rollback();
            throw new InvalidOperationException("The server started; the auto population settings were not saved.");
        }

        transaction.Commit();
    }

    private static void Write(SQLiteConnection connection, SQLiteTransaction transaction, string key, string value)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO offline_local_options(Key,Value) VALUES(@key,@value) " +
                              "ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value";
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@value", value);
        command.ExecuteNonQuery();
    }

    private static int ReadInt(SQLiteConnection connection, string key, int fallback)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Value FROM offline_local_options WHERE Key=@key LIMIT 1";
        command.Parameters.AddWithValue("@key", key);
        object? value = command.ExecuteScalar();
        return value != null && int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
            NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : fallback;
    }

    private static bool ReadBool(SQLiteConnection connection, string key, bool fallback)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Value FROM offline_local_options WHERE Key=@key LIMIT 1";
        command.Parameters.AddWithValue("@key", key);
        object? value = command.ExecuteScalar();
        return value != null && bool.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out bool parsed)
            ? parsed
            : fallback;
    }
}
