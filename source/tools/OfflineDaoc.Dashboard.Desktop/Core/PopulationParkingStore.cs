using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using OfflineDaoc.Launcher;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// The dashboard side of the durable parking table. It writes the Desired columns; Effective and
/// Pausable are owned by the server (a newly inserted row only gets neutral defaults, never an update).
/// Parking commands are queued for a running server, while desired state is enough for a stopped one
/// (the server reconciles it at the next start).
/// </summary>
internal sealed class PopulationParkingStore
{
    private readonly string _database;

    public PopulationParkingStore(string database) => _database = database;

    public bool ParkingTableExists { get; private set; }
    public bool CommandsTableExists { get; private set; }

    public IReadOnlyList<PopulationBotState> ReadStates()
    {
        if (!File.Exists(_database)) return Array.Empty<PopulationBotState>();
        using SQLiteConnection connection = Sql.OpenReadOnly(_database);
        if (!Sql.TableExists(connection, "offline_world_bots")) return Array.Empty<PopulationBotState>();

        ParkingTableExists = Sql.TableExists(connection, "offline_bot_parking");
        CommandsTableExists = Sql.TableExists(connection, "offline_bot_commands");
        string parkingColumns = ParkingTableExists
            ? "COALESCE(p.Desired,'active'), COALESCE(p.Effective,'active'), COALESCE(p.Pausable,0), " +
              "COALESCE(p.InGroup,0), COALESCE(p.DesiredUtc,''), COALESCE(p.EffectiveUtc,''), " +
              "COALESCE(p.ResumedUtc,''), COALESCE(p.DesiredReason,'')"
            : "'active', 'active', 0, 0, '', '', '', ''";
        string join = ParkingTableExists ? "LEFT JOIN offline_bot_parking p ON p.BotId=b.BotId" : string.Empty;

        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT b.BotId, b.Realm, b.ClassId, b.Level, b.IsOnline, b.IsRetired, {parkingColumns} " +
                              $"FROM offline_world_bots b {join} " +
                              "WHERE b.IsRetired=0 AND b.Level >= 36";
        var states = new List<PopulationBotState>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            states.Add(new PopulationBotState(
                reader.GetInt64(0),
                reader.GetInt32(1),
                reader.GetInt32(3),
                reader.GetInt32(2),
                reader.GetBoolean(4),
                reader.GetBoolean(5),
                reader.GetString(6),
                reader.GetString(7),
                reader.GetInt64(8) != 0,
                reader.GetInt64(9) != 0,
                reader.GetString(10),
                reader.GetString(11),
                reader.GetString(12),
                reader.GetString(13)));
        }

        return states;
    }

    /// <summary>Writes the dashboard-owned columns; an existing row keeps its server-owned Effective and Pausable.</summary>
    public bool SetDesired(long botId, bool parked, string reason)
    {
        if (botId <= 0 || !File.Exists(_database)) return false;
        using SQLiteConnection connection = Sql.OpenWritable(_database);
        using (var busy = connection.CreateCommand())
        {
            busy.CommandText = "PRAGMA busy_timeout=10000;";
            busy.ExecuteNonQuery();
        }

        if (!Sql.TableExists(connection, "offline_bot_parking"))
        {
            ParkingTableExists = false;
            return false;
        }

        ParkingTableExists = true;
        string desired = parked ? PopulationPlan.ParkedState : PopulationPlan.ActiveState;
        string now = DateTime.UtcNow.ToString("O");
        using SQLiteTransaction transaction = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO offline_bot_parking
                    (BotId, Desired, DesiredUtc, DesiredReason, Effective, EffectiveUtc, Pausable,
                     PausableSinceUtc, InGroup, ResumedUtc, LastError)
                VALUES (@id, @desired, @now, @reason, 'active', @now, 0, '', 0, '', '')
                ON CONFLICT(BotId) DO UPDATE SET
                    Desired=excluded.Desired,
                    DesiredUtc=excluded.DesiredUtc,
                    DesiredReason=excluded.DesiredReason
                """;
            command.Parameters.AddWithValue("@id", botId);
            command.Parameters.AddWithValue("@desired", desired);
            command.Parameters.AddWithValue("@now", now);
            command.Parameters.AddWithValue("@reason", reason);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
        return true;
    }

    /// <summary>Queues one Park or Resume command unless the same one is already pending.</summary>
    public bool QueueCommand(long botId, string commandType)
    {
        if (botId <= 0 || !File.Exists(_database)) return false;
        using SQLiteConnection connection = Sql.OpenWritable(_database);
        using (var busy = connection.CreateCommand())
        {
            busy.CommandText = "PRAGMA busy_timeout=10000;";
            busy.ExecuteNonQuery();
        }

        if (!Sql.TableExists(connection, "offline_bot_commands"))
        {
            CommandsTableExists = false;
            return false;
        }

        CommandsTableExists = true;
        string now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO offline_bot_commands (BotId, CommandType, RequestedUtc, State)
            SELECT @id, @type, @now, 'Pending'
            WHERE NOT EXISTS (
                SELECT 1 FROM offline_bot_commands
                WHERE BotId=@id AND CommandType=@type AND State IN ('Pending','Processing'))
            """;
        command.Parameters.AddWithValue("@id", botId);
        command.Parameters.AddWithValue("@type", commandType);
        command.Parameters.AddWithValue("@now", now);
        return command.ExecuteNonQuery() > 0;
    }
}
