#nullable enable

using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using System.IO;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// The one account row the client's ENTER AS GM may change (owner 2026-12-03). It opens the world database directly, like the
/// roster commands, so the server may keep running: the target account must be offline, and its row is read again at the next login.
/// </summary>
internal sealed class GmAccessStore
{
    private readonly string _database;

    public GmAccessStore(string database) => _database = database;

    internal sealed record AccountRow(string Name, int PrivLevel);

    public AccountRow? Read(string account)
    {
        using SQLiteConnection connection = Open();
        using SQLiteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT Name, PrivLevel FROM Account WHERE Name=@account COLLATE NOCASE LIMIT 1";
        command.Parameters.AddWithValue("@account", account);
        using SQLiteDataReader reader = command.ExecuteReader();
        return reader.Read()
            ? new AccountRow(reader.GetString(0), Convert.ToInt32(reader.GetValue(1), CultureInfo.InvariantCulture))
            : null;
    }

    /// <summary>The character names of the account, so the latest picture can tell whether it is still in the world.</summary>
    public IReadOnlyList<string> CharacterNames(string account)
    {
        using SQLiteConnection connection = Open();
        if (!Sql.TableExists(connection, "DOLCharacters") || !Sql.ColumnExists(connection, "DOLCharacters", "AccountName"))
            return Array.Empty<string>();

        using SQLiteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT Name FROM DOLCharacters WHERE AccountName=@account COLLATE NOCASE";
        command.Parameters.AddWithValue("@account", account);
        var names = new List<string>();
        using SQLiteDataReader reader = command.ExecuteReader();
        while (reader.Read())
            names.Add(reader.GetString(0));
        return names;
    }

    /// <summary>
    /// Writes the privilege level (2 for GM, 1 for player). When the account is the server's own account, the dashboard's
    /// Make Me a GM option is kept in step; it is read by the desktop Options tab, not by the server.
    /// </summary>
    public void Set(string account, bool enabled, bool updateLocalOption)
    {
        using SQLiteConnection connection = Open();
        using SQLiteTransaction transaction = connection.BeginTransaction();

        using (SQLiteCommand update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = "UPDATE Account SET PrivLevel=@level WHERE Name=@account COLLATE NOCASE";
            update.Parameters.AddWithValue("@level", enabled ? 2 : 1);
            update.Parameters.AddWithValue("@account", account);
            if (update.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("The account does not exist; enter the game once, then try again.");
        }

        if (updateLocalOption)
        {
            using (SQLiteCommand create = connection.CreateCommand())
            {
                create.Transaction = transaction;
                create.CommandText = "CREATE TABLE IF NOT EXISTS offline_local_options (Key TEXT PRIMARY KEY, Value TEXT NOT NULL)";
                create.ExecuteNonQuery();
            }

            using (SQLiteCommand option = connection.CreateCommand())
            {
                option.Transaction = transaction;
                option.CommandText = "INSERT INTO offline_local_options VALUES ('MakeMeGM', @value) " +
                                     "ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value";
                option.Parameters.AddWithValue("@value", enabled ? "true" : "false");
                option.ExecuteNonQuery();
            }
        }

        transaction.Commit();
    }

    private SQLiteConnection Open()
    {
        if (!File.Exists(_database))
            throw new InvalidOperationException("The prepared world database is missing.");

        SQLiteConnection connection = Sql.OpenWritable(_database);
        using (SQLiteCommand command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA busy_timeout=10000; PRAGMA foreign_keys=OFF;";
            command.ExecuteNonQuery();
        }
        return connection;
    }
}
