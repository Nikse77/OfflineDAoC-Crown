using System;
using System.Data.SQLite;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>Small helpers shared by everything that talks to the world database.</summary>
internal static class Sql
{
    public static SQLiteConnection OpenReadOnly(string database)
    {
        var connection = new SQLiteConnection($"Data Source={database};Version=3;Read Only=True;Pooling=False;Default Timeout=5");
        connection.Open();
        return connection;
    }

    public static SQLiteConnection OpenWritable(string database, int timeoutSeconds = 10)
    {
        var connection = new SQLiteConnection($"Data Source={database};Version=3;Pooling=False;Default Timeout={timeoutSeconds}");
        connection.Open();
        return connection;
    }

    public static bool TableExists(SQLiteConnection connection, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name";
        command.Parameters.AddWithValue("@name", table);
        return Convert.ToInt32(command.ExecuteScalar()) > 0;
    }

    public static bool ColumnExists(SQLiteConnection connection, string table, string column)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info([{table.Replace("]", "]]", StringComparison.Ordinal)}])";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (reader.GetString(1).Equals(column, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static string? ReadServerText(SQLiteConnection connection, string key)
    {
        if (!TableExists(connection, "ServerProperty"))
            return null;
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Value FROM ServerProperty WHERE `Key`=@key LIMIT 1";
        command.Parameters.AddWithValue("@key", key);
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    // Unlike ReadServerRate, a stored 0 is a real value here (startup_ramp_minutes = 0 means all bots at once).
    public static int ReadServerInteger(SQLiteConnection connection, string key, int fallback)
    {
        string? value = ReadServerText(connection, key);
        return value != null && int.TryParse(value, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out int parsed) ? parsed : fallback;
    }

    public static bool ReadServerBoolean(SQLiteConnection connection, string key, bool fallback)
    {
        string? value = ReadServerText(connection, key);
        return value != null && bool.TryParse(value, out bool parsed) ? parsed : fallback;
    }

    // Anything but an explicit "false" (including a missing row) reads as on.
    public static bool ReadSwitch(SQLiteConnection connection, string key)
    {
        if (!TableExists(connection, "ServerProperty"))
            return true;
        return !string.Equals(ReadServerText(connection, key), "false", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A switch that is off unless the server property says true (a missing row is off).</summary>
    public static bool ReadFlag(SQLiteConnection connection, string key) =>
        TableExists(connection, "ServerProperty") &&
        string.Equals(ReadServerText(connection, key), "true", StringComparison.OrdinalIgnoreCase);

    public static double ReadServerRate(SQLiteConnection connection, string key, double fallback)
    {
        string? value = ReadServerText(connection, key);
        return value != null && double.TryParse(value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double parsed) && parsed > 0
            ? parsed
            : fallback;
    }

    /// <summary>A non-negative multiplier where 0 is a real value (the bot realm point rate can switch the gain off).</summary>
    public static double ReadServerRateAllowZero(SQLiteConnection connection, string key, double fallback)
    {
        string? value = ReadServerText(connection, key);
        return value != null && double.TryParse(value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double parsed) && double.IsFinite(parsed) && parsed >= 0
            ? parsed
            : fallback;
    }
}
