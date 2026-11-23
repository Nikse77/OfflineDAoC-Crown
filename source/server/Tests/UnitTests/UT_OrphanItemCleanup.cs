using System;
using System.Data.SQLite;
using System.IO;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_OrphanItemCleanup
    {
        private string _path;

        [SetUp]
        public void SetUp()
        {
            _path = Path.Combine(Path.GetTempPath(), "orphan-cleanup-" + Guid.NewGuid().ToString("N") + ".db");

            using var connection = Open();
            Execute(connection, "CREATE TABLE ItemUnique (ItemUnique_ID TEXT PRIMARY KEY, Id_nb TEXT, Name TEXT)");
            Execute(connection, "CREATE TABLE Inventory (Inventory_ID TEXT PRIMARY KEY, UTemplate_Id TEXT)");
            Execute(connection, "INSERT INTO ItemUnique VALUES ('id-keep', 'keep', 'Keep')");
            Execute(connection, "INSERT INTO ItemUnique VALUES ('id-orphan-1', 'orphan-1', 'Orphan 1')");
            Execute(connection, "INSERT INTO ItemUnique VALUES ('id-orphan-2', 'orphan-2', 'Orphan 2')");
            Execute(connection, "INSERT INTO Inventory VALUES ('inv-1', 'keep')");
        }

        [TearDown]
        public void TearDown()
        {
            SQLiteConnection.ClearAllPools();
            foreach (string suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                string path = _path + suffix;
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Test]
        public void DeletesEveryUnreferencedItemAndKeepsTheReferencedOne()
        {
            using (var connection = Open())
                Execute(connection, OrphanItemCleanup.DeleteSql);

            using (var connection = Open())
            {
                Assert.That(Scalar(connection, "SELECT COUNT(*) FROM ItemUnique"), Is.EqualTo(1L));
                Assert.That(Scalar(connection, "SELECT Id_nb FROM ItemUnique"), Is.EqualTo("keep"));
            }
        }

        [Test]
        public void SecondRunIsIdempotent()
        {
            for (int run = 0; run < 2; run++)
            {
                using var connection = Open();
                Execute(connection, OrphanItemCleanup.DeleteSql);
            }

            using var check = Open();
            Assert.That(Scalar(check, "SELECT COUNT(*) FROM ItemUnique"), Is.EqualTo(1L));
        }

        private SQLiteConnection Open()
        {
            var connection = new SQLiteConnection($"Data Source={_path};Pooling=False;");
            connection.Open();
            return connection;
        }

        private static void Execute(SQLiteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        private static object Scalar(SQLiteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return command.ExecuteScalar();
        }
    }
}
