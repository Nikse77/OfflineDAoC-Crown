using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    [NonParallelizable]
    public class UT_RealmCrownView
    {
        private EpicTestServerScope _server;

        [SetUp]
        public void SetUp() => _server = new EpicTestServerScope();

        [TearDown]
        public void TearDown() => _server?.Dispose();

        private sealed class TestBot : GameBot
        {
            private TestBot() : base((OfflineWorldBotRecord)null) { }
            public override eRealm Realm { get; set; }
            public override string Name { get; set; } = string.Empty;
        }

        private static TestBot Bot(eRealm realm, string name = "")
        {
            var bot = (TestBot)RuntimeHelpers.GetUninitializedObject(typeof(TestBot));
            bot.Realm = realm;
            bot.Name = name;
            return bot;
        }

        private static GamePlayer HighKing() =>
            (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));

        [Test]
        public void EmptyViewHasNoKingsOrHighKings()
        {
            Assert.That(RealmCrownView.Empty.IsKing(null), Is.False);
            Assert.That(RealmCrownView.Empty.IsKing(Bot(eRealm.Albion)), Is.False);
            Assert.That(RealmCrownView.Empty.HasHighKing(eRealm.Albion), Is.False);
            Assert.That(RealmCrownView.Empty.HasHighKing(eRealm.Midgard), Is.False);
            Assert.That(RealmCrownView.Empty.HasHighKing(eRealm.Hibernia), Is.False);
        }

        [Test]
        public void PublishedViewReflectsCrownedVacantAndHighKingChanges()
        {
            var king = Bot(eRealm.Albion, "King");
            GamePlayer highKing = HighKing();

            RealmCrownView crowned = RealmCrownView.Create(king, null, null, highKing, null, null);
            Assert.That(crowned.IsKing(king), Is.True);
            Assert.That(crowned.HasHighKing(eRealm.Albion), Is.True);

            RealmCrownView highKingVacated = RealmCrownView.Create(king, null, null, null, null, null);
            Assert.That(highKingVacated.IsKing(king), Is.True);
            Assert.That(highKingVacated.HasHighKing(eRealm.Albion), Is.False);

            RealmCrownView kingVacated = RealmCrownView.Create(null, null, null, null, null, null);
            Assert.That(kingVacated.IsKing(king), Is.False);
            Assert.That(kingVacated.HasHighKing(eRealm.Albion), Is.False);
        }

        [Test]
        public void KingMatchUsesReferenceNotName()
        {
            var king = Bot(eRealm.Albion, "SameName");
            var otherAlbion = Bot(eRealm.Albion, "SameName");
            var otherRealm = Bot(eRealm.Midgard, "SameName");
            RealmCrownView view = RealmCrownView.Create(king, null, null, null, null, null);

            Assert.That(view.IsKing(king), Is.True);
            Assert.That(view.IsKing(otherAlbion), Is.False);
            Assert.That(view.IsKing(otherRealm), Is.False);
            Assert.That(view.IsKing(null), Is.False);
        }

        [Test]
        public void HighKingFlagsAreReadPerRealm()
        {
            RealmCrownView view = RealmCrownView.Create(null, null, null, null, HighKing(), null);

            Assert.That(view.HasHighKing(eRealm.Albion), Is.False);
            Assert.That(view.HasHighKing(eRealm.Midgard), Is.True);
            Assert.That(view.HasHighKing(eRealm.Hibernia), Is.False);
        }
    }
}
