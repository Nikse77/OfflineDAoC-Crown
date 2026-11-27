using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_BotReleaseWalk
    {
        [Test]
        public void ABotWithNoPartyThatReleasesInAFrontierPicksItsNextTaskFromTheKeep()
        {
            Assert.Multiple(() =>
            {
                Assert.That(GameBot.ReturnsAfterRelease(true, true, false), Is.False, "no party, frontier: it picks its next task from the keep");
                Assert.That(GameBot.ReturnsAfterRelease(true, true, true), Is.True, "a party member outside the RvR wait still returns to its party");
                Assert.That(GameBot.ReturnsAfterRelease(true, false, false), Is.True, "outside a frontier nothing changes");
                Assert.That(GameBot.ReturnsAfterRelease(true, false, true), Is.True);
                Assert.That(GameBot.ReturnsAfterRelease(false, true, false), Is.False, "a party that disbanded never returns");
                Assert.That(GameBot.ReturnsAfterRelease(false, false, true), Is.False);
            });
        }

        [Test]
        public void AMemberThatDiesBeforeItsPartyHasMetUpDoesNotWaitAtTheKeep()
        {
            Assert.Multiple(() =>
            {
                Assert.That(GameBot.WaitsAtFrontierKeep(true, true, true, true, groupAssembling: true), Is.False, "nobody fetches it during the meetup");
                Assert.That(GameBot.WaitsAtFrontierKeep(true, true, true, true, groupAssembling: false), Is.True, "after the meetup the leader fetches it");
                Assert.That(GameBot.IsRvrPartyCasualty(true, true, true, true), Is.True, "it is still an RvR casualty, so it never carries the return flag");
                Assert.That(GameBot.ReturnsAfterRelease(true, true, true, rvrCasualty: true), Is.False, "no return flag during the meetup either");
            });
        }

        [Test]
        public void TheEndOfAWaitAtTheKeepIsWrittenWithHowLongAndHowFarTheLeaderWas()
        {
            Assert.Multiple(() =>
            {
                Assert.That(GameBot.PickupLogText("Wileishelm", 2761, 462_500, "pickup", 480),
                    Is.EqualTo("RVR_RELEASED_MEMBER_PICKED_UP bot=\"Wileishelm\" id=2761 waitedSeconds=462 how=pickup leaderDistance=480"));
                Assert.That(GameBot.PickupLogText("Astra", 2956, 0, "left-party", null), Does.EndWith("how=left-party leaderDistance=none"));
                Assert.That(GameBot.PickupLogText("Astra", 2956, -5, "pickup", 10), Does.Contain("waitedSeconds=0"), "never a negative wait");
            });
        }

        [Test]
        public void ABattlegroundPartyCasualtyWaitsAtItsPortalKeep()
        {
            Assert.Multiple(() =>
            {
                Assert.That(GameBot.IsBattlegroundPartyCasualty(true, false, false, true, 252, 22, true, true), Is.True,
                    "autonomous battleground party member in Thidranki");
                Assert.That(GameBot.IsBattlegroundPartyCasualty(true, false, false, false, 252, 22, true, true), Is.False,
                    "no party, nobody to fetch it");
                Assert.That(GameBot.IsBattlegroundPartyCasualty(true, false, false, true, 252, 22, false, true), Is.False,
                    "not on battleground duty");
                Assert.That(GameBot.IsBattlegroundPartyCasualty(true, false, false, true, 1, 22, true, true), Is.False,
                    "not a battleground");
                Assert.That(GameBot.IsBattlegroundPartyCasualty(true, false, false, true, 252, 25, true, true), Is.False,
                    "out of the bracket");
                Assert.That(GameBot.IsBattlegroundPartyCasualty(true, false, false, true, 252, 22, true, false), Is.False,
                    "not a battleground party");
                Assert.That(GameBot.IsBattlegroundPartyCasualty(false, false, false, true, 252, 22, true, true), Is.False,
                    "not an autonomous world bot");
                Assert.That(GameBot.ReturnsAfterRelease(true, false, true, rvrCasualty: true), Is.False,
                    "the waiting battleground casualty is not in the return state");
            });
        }

        [Test]
        public void ABattlegroundPickupIsWrittenWithThePortalPrefix()
        {
            Assert.That(GameBot.BattlegroundPickupLogText("Wileishelm", 2761, 61_000, "battleground-pickup", 120),
                Is.EqualTo("BG_RELEASED_MEMBER_PICKED_UP bot=\"Wileishelm\" id=2761 waitedSeconds=61 " +
                           "how=battleground-pickup leaderDistance=120"));
        }

        [Test]
        public void AnRvrCasualtyInAPartyWaitsAtTheKeepAndNeverCarriesTheReturnFlag()
        {
            Assert.Multiple(() =>
            {
                Assert.That(GameBot.WaitsAtFrontierKeep(true, true, true, true), Is.True, "autonomous RvR bot in a party, released in a frontier");
                Assert.That(GameBot.WaitsAtFrontierKeep(true, true, true, false), Is.False, "no party, nobody to wait for");
                Assert.That(GameBot.WaitsAtFrontierKeep(true, true, false, true), Is.False, "not on RvR duty");
                Assert.That(GameBot.WaitsAtFrontierKeep(false, true, true, true), Is.False, "released outside a frontier");
                Assert.That(GameBot.WaitsAtFrontierKeep(true, false, true, true), Is.False, "not an autonomous world bot");
                Assert.That(GameBot.ReturnsAfterRelease(true, true, true, rvrCasualty: true), Is.False, "the waiting casualty is not in the return state");
                Assert.That(GameBot.ReturnsAfterRelease(true, false, true, rvrCasualty: false), Is.True, "PvE keeps its walk back");
            });
        }
    }
}
