using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-07 (relic raid, C6): a relic carrier takes only the passage home, after its group.</summary>
    [TestFixture]
    public class UT_RelicPorter
    {
        [TestCase(eRealm.Albion, (ushort)100, "home_necklace", true)]   // Midgard's frontier, home to Hadrian's Wall
        [TestCase(eRealm.Albion, (ushort)200, "home_necklace", true)]   // Hibernia's frontier, home
        [TestCase(eRealm.Albion, (ushort)1, "home_necklace", false)]    // already home
        [TestCase(eRealm.Albion, (ushort)100, "emain_necklace", false)] // to the other enemy frontier
        [TestCase(eRealm.Albion, (ushort)1, "odin_necklace", false)]    // from home out again
        [TestCase(eRealm.Midgard, (ushort)1, "city_necklace", false)]   // capital
        [TestCase(eRealm.Hibernia, (ushort)1, "home_necklace", true)]
        [TestCase(eRealm.None, (ushort)1, "home_necklace", false)]
        public void OnlyThePassageHome(eRealm realm, ushort porterRegion, string medallion, bool allowed) =>
            Assert.That(AutonomousFrontierTransport.RelicPassageAllowed(realm, porterRegion, medallion), Is.EqualTo(allowed));

        [TestCase(0, 0L, 0L, true)]            // the group has crossed
        [TestCase(3, 1_000L, 30_000L, false)]  // wait for them
        [TestCase(3, 1_000L, 61_000L, true)]   // a minute is enough
        public void TheCarrierCrossesLast(int companions, long since, long now, bool boards) =>
            Assert.That(AutonomousFrontierTransport.CarrierBoardsNow(companions, since, now), Is.EqualTo(boards));
    }
}
