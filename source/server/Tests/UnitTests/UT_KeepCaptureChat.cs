using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// The keep chat must react only to a real frontier keep capture by a lord kill, and only for
    /// the two player realms involved. Towers, battlegrounds, relic keeps and portal keeps are not
    /// announced by this chat.
    /// </summary>
    [TestFixture]
    public class UT_KeepCaptureChat
    {
        [Test]
        public void ARealFrontierKeepCaptureIsAnnounced()
        {
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Albion, eRealm.Midgard, false, false, false, false), Is.True);
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Midgard, eRealm.Hibernia, false, false, false, false), Is.True);
        }

        [Test]
        public void SameRealmOrUnknownRealmIsNotAnnounced()
        {
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Albion, eRealm.Albion, false, false, false, false), Is.False);
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.None, eRealm.Midgard, false, false, false, false), Is.False);
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Albion, eRealm.None, false, false, false, false), Is.False);
        }

        [Test]
        public void RelicPortalTowerAndBattlegroundAreNotAnnounced()
        {
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Albion, eRealm.Midgard, true, false, false, false), Is.False);
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Albion, eRealm.Midgard, false, true, false, false), Is.False);
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Albion, eRealm.Midgard, false, false, true, false), Is.False);
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Albion, eRealm.Midgard, false, false, false, true), Is.False);
        }
    }
}
