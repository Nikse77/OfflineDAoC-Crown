using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-25: an ambusher's approach and its pet. The follow order stops one unit beyond its minimum, while the approach counts the
    /// target as reached only inside the range, so the follow must stop a little inside it; and a hidden ambusher keeps no pet, because the
    /// Hunter's pet does not stealth with it.
    /// </summary>
    [TestFixture]
    public class UT_AmbusherRules
    {
        [TestCase(200, 175)] [TestCase(1_000, 975)] [TestCase(30, 5)] [TestCase(26, 1)] [TestCase(25, 1)] [TestCase(1, 1)]
        public void TheApproachStopsInsideTheRangeTheArrivalTestUses(int range, int followDistance) =>
            Assert.That(BotRvrAmbush.AmbushFollowDistance(range), Is.EqualTo(followDistance));

        [TestCase(false, false, true)] [TestCase(false, true, true)] [TestCase(true, false, true)] [TestCase(true, true, false)]
        public void AnAmbusherDoesNotSummonItsPetWhileHidden(bool ambusher, bool stealthed, bool maySummon) =>
            Assert.That(AutonomousAmbushStealth.MaySummonPet(ambusher, stealthed), Is.EqualTo(maySummon));
    }
}
