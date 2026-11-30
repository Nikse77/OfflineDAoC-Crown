using System;
using System.Data.SQLite;
using System.IO;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop;

namespace DOL.GS.Tests;

[TestFixture]
public sealed class UT_PopulationParkingStore
{
    private static string TempDatabase() =>
        Path.Combine(Path.GetTempPath(), "population-parking-" + Guid.NewGuid().ToString("N") + ".db");

    private static void Execute(SQLiteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void CreateFullSchema(string path)
    {
        using SQLiteConnection connection = Sql.OpenWritable(path);
        Execute(connection, "CREATE TABLE offline_world_bots (BotId INTEGER PRIMARY KEY, Realm INTEGER NOT NULL, " +
                            "ClassId INTEGER NOT NULL, Level INTEGER NOT NULL, IsOnline INTEGER NOT NULL, IsRetired INTEGER NOT NULL)");
        Execute(connection, "CREATE TABLE offline_bot_parking (Id INTEGER PRIMARY KEY AUTOINCREMENT, " +
                            "BotId INTEGER NOT NULL UNIQUE, Desired TEXT NOT NULL, DesiredUtc TEXT, DesiredReason TEXT, " +
                            "Effective TEXT NOT NULL, EffectiveUtc TEXT, Pausable INTEGER NOT NULL DEFAULT 0, " +
                            "PausableSinceUtc TEXT, InGroup INTEGER NOT NULL DEFAULT 0, ResumedUtc TEXT, LastError TEXT)");
        Execute(connection, "CREATE TABLE offline_bot_commands (CommandId INTEGER PRIMARY KEY AUTOINCREMENT, " +
                            "BotId INTEGER NOT NULL, CommandType TEXT NOT NULL, RequestedUtc TEXT NOT NULL, " +
                            "State TEXT NOT NULL, RequestedByAccount TEXT, CompletedUtc TEXT, Error TEXT)");
        Execute(connection, "INSERT INTO offline_world_bots VALUES (1,1,6,36,1,0)");
        Execute(connection, "INSERT INTO offline_bot_parking " +
                            "(BotId,Desired,DesiredUtc,DesiredReason,Effective,EffectiveUtc,Pausable,PausableSinceUtc,InGroup,ResumedUtc,LastError) " +
                            "VALUES (1,'active','2026-11-30T10:00:00.0000000Z','', 'active','2026-11-30T10:00:00.0000000Z',1,'2026-11-30T10:00:00.0000000Z',0,'','')");
    }

    [Test]
    public void ReadsTheJoinedState()
    {
        string path = TempDatabase();
        try
        {
            CreateFullSchema(path);
            var store = new PopulationParkingStore(path);
            var states = store.ReadStates();

            Assert.That(store.ParkingTableExists, Is.True);
            Assert.That(store.CommandsTableExists, Is.True);
            Assert.That(states, Has.Count.EqualTo(1));
            Assert.Multiple(() =>
            {
                Assert.That(states[0].BotId, Is.EqualTo(1));
                Assert.That(states[0].Band, Is.EqualTo(OfflineDaoc.Launcher.PopulationBand.Levels36To49));
                Assert.That(states[0].Desired, Is.EqualTo("active"));
                Assert.That(states[0].Effective, Is.EqualTo("active"));
                Assert.That(states[0].Pausable, Is.True);
                Assert.That(states[0].InGroup, Is.False);
            });
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void WritesOnlyDesiredAndInsertsAMissingRow()
    {
        string path = TempDatabase();
        try
        {
            CreateFullSchema(path);
            using (SQLiteConnection connection = Sql.OpenWritable(path))
                Execute(connection, "INSERT INTO offline_world_bots VALUES (2,1,1,50,0,0)");

            var store = new PopulationParkingStore(path);
            Assert.That(store.SetDesired(1, true, "cap"), Is.True);
            Assert.That(store.SetDesired(2, true, "cap"), Is.True);

            using SQLiteConnection read = Sql.OpenReadOnly(path);
            using var command = read.CreateCommand();
            command.CommandText = "SELECT BotId,Desired,Effective,Pausable,DesiredReason FROM offline_bot_parking ORDER BY BotId";
            using var reader = command.ExecuteReader();
            Assert.That(reader.Read(), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(reader.GetInt64(0), Is.EqualTo(1));
                Assert.That(reader.GetString(1), Is.EqualTo("parked"));
                Assert.That(reader.GetString(2), Is.EqualTo("active"), "Effective is server-owned and must not change");
                Assert.That(reader.GetInt64(3), Is.EqualTo(1), "Pausable is server-owned and must not change");
                Assert.That(reader.GetString(4), Is.EqualTo("cap"));
            });
            Assert.That(reader.Read(), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(reader.GetInt64(0), Is.EqualTo(2));
                Assert.That(reader.GetString(1), Is.EqualTo("parked"));
                Assert.That(reader.GetString(2), Is.EqualTo("active"));
                Assert.That(reader.GetInt64(3), Is.EqualTo(0));
            });
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void QueuesTheSameCommandOnlyOnce()
    {
        string path = TempDatabase();
        try
        {
            CreateFullSchema(path);
            var store = new PopulationParkingStore(path);
            Assert.Multiple(() =>
            {
                Assert.That(store.QueueCommand(1, "Park"), Is.True);
                Assert.That(store.QueueCommand(1, "Park"), Is.False);
            });

            using SQLiteConnection connection = Sql.OpenReadOnly(path);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM offline_bot_commands WHERE BotId=1 AND CommandType='Park' AND State='Pending'";
            Assert.That(Convert.ToInt32(command.ExecuteScalar()), Is.EqualTo(1));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void MissingParkingTableIsReportedWithoutThrowing()
    {
        string path = TempDatabase();
        try
        {
            using (SQLiteConnection connection = Sql.OpenWritable(path))
            {
                Execute(connection, "CREATE TABLE offline_world_bots (BotId INTEGER PRIMARY KEY, Realm INTEGER NOT NULL, " +
                                    "ClassId INTEGER NOT NULL, Level INTEGER NOT NULL, IsOnline INTEGER NOT NULL, IsRetired INTEGER NOT NULL)");
                Execute(connection, "INSERT INTO offline_world_bots VALUES (1,1,6,36,1,0)");
            }

            var store = new PopulationParkingStore(path);
            var states = store.ReadStates();
            Assert.Multiple(() =>
            {
                Assert.That(states, Has.Count.EqualTo(1), "the roster is still readable without a parking table");
                Assert.That(states[0].Desired, Is.EqualTo("active"));
                Assert.That(store.ParkingTableExists, Is.False);
                Assert.That(store.SetDesired(1, true, "cap"), Is.False);
            });
        }
        finally
        {
            File.Delete(path);
        }
    }
}
