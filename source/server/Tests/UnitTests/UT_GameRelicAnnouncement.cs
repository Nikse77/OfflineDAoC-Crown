using NUnit.Framework;

namespace DOL.GS.Tests
{
    /// <summary>
    /// The relic announcement reuses the keep capture cue: one sound per player realm. The mapping is
    /// pinned here so a future keep sound change does not silently leave the relic cue behind.
    /// </summary>
    [TestFixture]
    public class UT_GameRelicAnnouncement
    {
        [TestCase(eRealm.Albion, 220)]
        [TestCase(eRealm.Midgard, 218)]
        [TestCase(eRealm.Hibernia, 219)]
        [TestCase(eRealm.None, 0)]
        public void TheRelicAnnouncementUsesTheKeepCaptureSound(eRealm realm, int expected)
        {
            Assert.That((int)GameRelicPad.RelicAnnouncementSound(realm), Is.EqualTo(expected));
        }
    }
}
