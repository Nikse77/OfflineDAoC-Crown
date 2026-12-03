using System.Data.SQLite;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop;

namespace DOL.UnitTests
{
    /// <summary>
    /// The one account row the client window's ENTER AS GM changes (owner 2026-12-03). The tests use a temporary world database:
    /// the played one is never touched.
    /// </summary>
    [TestFixture]
    public class UT_GmAccessStore
    {
        private string _folder = string.Empty;
        private string _database = string.Empty;

        [SetUp] public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "gm-access-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _database = Path.Combine(_folder, "world.sqlite3");
            SQLiteConnection.CreateFile(_database);

            using var connection = Sql.OpenWritable(_database);
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE Account (Name TEXT PRIMARY KEY, PrivLevel INTEGER NOT NULL);
                CREATE TABLE DOLCharacters (Name TEXT PRIMARY KEY, AccountName TEXT NOT NULL);
                CREATE TABLE offline_local_options (Key TEXT PRIMARY KEY, Value TEXT NOT NULL);
                INSERT INTO Account VALUES ('owner', 2), ('client', 1);
                INSERT INTO DOLCharacters VALUES ('Ownerchar', 'owner'), ('Clientchar', 'client');
                """;
            command.ExecuteNonQuery();
        }

        [TearDown] public void TearDown()
        {
            try { Directory.Delete(_folder, recursive: true); }
            catch (IOException) { }
        }

        [Test] public void TheAccountIsFoundIgnoringCase()
        {
            var store = new GmAccessStore(_database);
            GmAccessStore.AccountRow? row = store.Read("CLIENT");
            Assert.That(row, Is.Not.Null);
            Assert.That((row!.Name, row.PrivLevel), Is.EqualTo(("client", 1)));
            Assert.That(store.Read("missing"), Is.Null);
        }

        [Test] public void TheCharacterNamesBelongToThatAccountOnly()
        {
            var store = new GmAccessStore(_database);
            Assert.That(store.CharacterNames("client"), Is.EqualTo(new[] { "Clientchar" }));
            Assert.That(store.CharacterNames("owner"), Is.EqualTo(new[] { "Ownerchar" }));
            Assert.That(store.CharacterNames("missing"), Is.Empty);
        }

        [Test] public void RaisingAndLoweringTheLevelChangesOnlyThatAccount()
        {
            var store = new GmAccessStore(_database);
            store.Set("client", enabled: true, updateLocalOption: false);
            Assert.That(store.Read("client")!.PrivLevel, Is.EqualTo(2));
            Assert.That(store.Read("owner")!.PrivLevel, Is.EqualTo(2), "another account is left alone");

            store.Set("client", enabled: false, updateLocalOption: false);
            Assert.That(store.Read("client")!.PrivLevel, Is.EqualTo(1));
        }

        [Test] public void TheServerAccountKeepsTheDashboardOptionInStep()
        {
            var store = new GmAccessStore(_database);
            store.Set("owner", enabled: false, updateLocalOption: true);
            Assert.That(store.Read("owner")!.PrivLevel, Is.EqualTo(1));

            using var connection = Sql.OpenReadOnly(_database);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Value FROM offline_local_options WHERE Key='MakeMeGM'";
            Assert.That(command.ExecuteScalar(), Is.EqualTo("false"));
        }

        [Test] public void AnUnknownAccountIsRefusedWithoutChangingAnything()
        {
            var store = new GmAccessStore(_database);
            Assert.Throws<System.InvalidOperationException>(() => store.Set("missing", enabled: true, updateLocalOption: false));
            Assert.That(store.Read("owner")!.PrivLevel, Is.EqualTo(2));
            Assert.That(store.Read("client")!.PrivLevel, Is.EqualTo(1));
        }
    }
}
