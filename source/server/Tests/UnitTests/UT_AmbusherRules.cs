using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-25: an ambusher's approach and its pet. The follow order stops one unit beyond its minimum, while the approach counts the
    /// target as reached only inside the range, so the follow must stop a little inside it; and a hidden ambusher keeps no pet, because the
    /// Hunter's pet does not stealth with it.
    /// Owner 2026-11-26: an approach that is already hidden must stay hidden; only a bot that is not hidden yet waits for the 2,000-unit
    /// entry range. Otherwise the bot left stealth on the way and entered it again at 2,000, visibly dancing in and out of stealth.
    /// </summary>
    [TestFixture]
    public class UT_AmbusherRules
    {
        [TestCase(200, 175)] [TestCase(1_000, 975)] [TestCase(30, 5)] [TestCase(26, 1)] [TestCase(25, 1)] [TestCase(1, 1)]
        public void TheApproachStopsInsideTheRangeTheArrivalTestUses(int range, int followDistance) =>
            Assert.That(BotRvrAmbush.AmbushFollowDistance(range), Is.EqualTo(followDistance));

        [TestCase(false, 1_000, true)]
        [TestCase(false, 2_000, true)]
        [TestCase(false, 2_001, false)]
        [TestCase(true, 2_001, true)]
        [TestCase(true, 4_000, true)]
        [TestCase(true, 6_000, true)]
        public void AHiddenApproachIsNotInterruptedAtTheEntryRange(bool alreadyHidden, int distance, bool hides) =>
            Assert.That(BotRvrAmbush.HidesThroughApproach(alreadyHidden, distance), Is.EqualTo(hides));

        [TestCase(5_000, true)]
        [TestCase(6_000, true)]
        [TestCase(6_001, false)]
        public void TheApproachReachesAsFarAsTheFollowOrder(int distance, bool within) =>
            Assert.That(BotRvrAmbush.WithinApproachDistance(distance), Is.EqualTo(within));

        [TestCase(false, false, true)] [TestCase(false, true, true)] [TestCase(true, false, true)] [TestCase(true, true, false)]
        public void AnAmbusherDoesNotSummonItsPetWhileHidden(bool ambusher, bool stealthed, bool maySummon) =>
            Assert.That(AutonomousAmbushStealth.MaySummonPet(ambusher, stealthed), Is.EqualTo(maySummon));

        [TestCase(false, true, false, false, true, false, false, false)] // not an ambusher
        [TestCase(true, false, false, false, true, false, false, false)] // pet already present
        [TestCase(true, true, true, false, true, false, false, false)] // hidden, no melee
        [TestCase(true, true, true, true, true, false, false, true)] // attacked in melee while hidden
        [TestCase(true, true, false, false, true, false, false, false)] // bow, first arrow not released
        [TestCase(true, true, false, false, true, true, false, true)] // bow, first arrow released
        [TestCase(true, true, false, false, true, false, true, true)] // bow stalled beyond the fallback
        [TestCase(true, true, false, true, true, false, false, true)] // melee during the bow
        [TestCase(true, true, false, false, false, false, false, true)] // no bow in use
        public void TheAmbusherPetComesAfterTheFirstArrowOrAtOnceInMelee(
            bool ambusher, bool petMissing, bool stealthed, bool meleePressure, bool fightsAtRange,
            bool firstShotReleased, bool waitingTimedOut, bool maySummon) =>
            Assert.That(
                AutonomousAmbushStealth.MaySummonPetAfterAmbush(
                    ambusher, petMissing, stealthed, meleePressure, fightsAtRange, firstShotReleased, waitingTimedOut),
                Is.EqualTo(maySummon));

        [TestCase(false, eActiveWeaponSlot.Distance, false)]
        [TestCase(true, eActiveWeaponSlot.Distance, true)]
        [TestCase(true, eActiveWeaponSlot.Standard, false)]
        [TestCase(false, eActiveWeaponSlot.Standard, false)]
        public void OnlyAReleasedRangedActionIsTheFirstArrow(
            bool actionChanged, eActiveWeaponSlot slot, bool released) =>
            Assert.That(AutonomousAmbushStealth.RangedShotReleased(actionChanged, slot), Is.EqualTo(released));
    }
}
