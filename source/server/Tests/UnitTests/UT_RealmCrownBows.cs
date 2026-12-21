using DOL.GS;
using DOL.GS.PacketHandler;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-12: the crown greeting rules: own capital, 350 units, gender and one greeting per entry.</summary>
    [TestFixture]
    public class UT_RealmCrownBows
    {
        [TestCase(eRealm.Albion, 10)]
        [TestCase(eRealm.Midgard, 101)]
        [TestCase(eRealm.Hibernia, 201)]
        [TestCase(eRealm.None, 0)]
        public void TheCapitalRegionIsTheRealmsOwn(eRealm realm, int expected) =>
            Assert.That(RealmCrownBows.CapitalRegionId(realm), Is.EqualTo(expected));

        [TestCase(true, true, eRealm.Albion, eRealm.Albion, 10, true, true)]
        [TestCase(false, true, eRealm.Albion, eRealm.Albion, 10, true, false)]
        [TestCase(true, false, eRealm.Albion, eRealm.Albion, 10, true, false)]
        [TestCase(true, true, eRealm.Albion, eRealm.Midgard, 10, true, false)]
        [TestCase(true, true, eRealm.Albion, eRealm.Albion, 101, true, false)]
        [TestCase(true, true, eRealm.Albion, eRealm.Albion, 10, false, false)]
        public void OnlyALivingRulerInItsOwnCapitalCounts(bool alive, bool active, eRealm rulerRealm, eRealm crownRealm,
            int regionId, bool isCapitalCity, bool expected) =>
            Assert.That(RealmCrownBows.IsInOwnCapital(alive, active, rulerRealm, crownRealm, regionId, isCapitalCity),
                Is.EqualTo(expected));

        [TestCase(eGender.Male, 0, eEmote.Bow)]
        [TestCase(eGender.Male, 59, eEmote.Bow)]
        [TestCase(eGender.Male, 60, eEmote.Military)]
        [TestCase(eGender.Male, 99, eEmote.Military)]
        [TestCase(eGender.Neutral, 59, eEmote.Bow)]
        [TestCase(eGender.Neutral, 60, eEmote.Military)]
        [TestCase(eGender.Female, 0, eEmote.Curtsey)]
        [TestCase(eGender.Female, 99, eEmote.Curtsey)]
        public void MalesAndNeutralsBowOrSaluteFemalesCurtsey(eGender gender, int roll, eEmote expected) =>
            Assert.That(RealmCrownBows.EmoteFor(gender, roll), Is.EqualTo(expected));

        [Test]
        public void OnlyAnEligibleSubjectGreetsTheRuler()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RealmCrownBows.ShouldBow(false, true, true, false, false, false, false), Is.True);
                Assert.That(RealmCrownBows.ShouldBow(true, true, true, false, false, false, false), Is.False, "the ruler itself");
                Assert.That(RealmCrownBows.ShouldBow(false, false, true, false, false, false, false), Is.False, "dead");
                Assert.That(RealmCrownBows.ShouldBow(false, true, false, false, false, false, false), Is.False, "not in the world");
                Assert.That(RealmCrownBows.ShouldBow(false, true, true, true, false, false, false), Is.False, "in combat");
                Assert.That(RealmCrownBows.ShouldBow(false, true, true, false, true, false, false), Is.False, "stealthed");
                Assert.That(RealmCrownBows.ShouldBow(false, true, true, false, false, true, false), Is.False, "a controlled pet");
                Assert.That(RealmCrownBows.ShouldBow(false, true, true, false, false, false, true), Is.False, "a decoration");
            });
        }

        [TestCase(true, 5L, 5L, true)]
        [TestCase(true, 5L, 6L, false, TestName = "A new entry allows a new greeting")]
        [TestCase(false, 0L, 5L, false)]
        public void TheSameSubjectGreetsOncePerEntry(bool hasSession, long lastSession, long session, bool expected) =>
            Assert.That(RealmCrownBows.GreetedAlready(hasSession, lastSession, session), Is.EqualTo(expected));

        [TestCase(true, true, false, TestName = "A bot is not a pet even when its brain is controlled")]
        [TestCase(false, true, true)]
        [TestCase(true, false, false)]
        [TestCase(false, false, false)]
        public void OnlyNonBotControlledLivingsArePets(bool isBot, bool controlledBrain, bool expected) =>
            Assert.That(RealmCrownBows.IsControlledPet(isBot, controlledBrain), Is.EqualTo(expected));

        [TestCase(false, 0, 0, 100, 100, 50, false)]
        [TestCase(true, 0, 0, 50, 0, 50, false)]
        [TestCase(true, 0, 0, 51, 0, 50, true)]
        [TestCase(true, 0, 0, 30, 40, 50, false)]
        [TestCase(true, 0, 0, 30, 41, 50, true)]
        public void ARulerIsRescannedAfterEnoughMovement(bool hasScan, int lastX, int lastY, int x, int y, int threshold,
            bool expected) =>
            Assert.That(RealmCrownBows.MovedEnough(hasScan, lastX, lastY, x, y, threshold), Is.EqualTo(expected));
    }
}
