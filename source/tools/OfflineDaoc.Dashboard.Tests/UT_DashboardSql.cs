using System;
using System.Data.SQLite;
using System.IO;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop;

namespace DOL.UnitTests
{
    /// <summary>The server-property readers of the dashboard: the bot realm point rate can be zero.</summary>
    [TestFixture]
    public class UT_DashboardSql
    {
        [Test]
        public void AZeroBotRealmPointRateIsARealValue()
        {
            string path = Path.Combine(Path.GetTempPath(), "dashboard-sql-" + Guid.NewGuid().ToString("N") + ".db");
            try
            {
                SQLiteConnection.CreateFile(path);
                using (SQLiteConnection connection = Sql.OpenWritable(path))
                using (SQLiteCommand command = connection.CreateCommand())
                {
                    command.CommandText = "CREATE TABLE ServerProperty (Key TEXT UNIQUE, Value TEXT)";
                    command.ExecuteNonQuery();
                    command.CommandText = "INSERT INTO ServerProperty (Key, Value) VALUES ('bot_rr3_rp_rate', '0')";
                    command.ExecuteNonQuery();
                }

                using SQLiteConnection read = Sql.OpenReadOnly(path);
                Assert.That(Sql.ReadServerRateAllowZero(read, "bot_rr3_rp_rate", 0.25), Is.EqualTo(0));
                Assert.That(Sql.ReadServerRate(read, "bot_rr3_rp_rate", 0.25), Is.EqualTo(0.25),
                    "the older reader treats zero as missing");
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
