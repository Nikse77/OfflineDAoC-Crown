using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_RealmCrownPolicy
    {
        private static RealmCrownPolicy.Candidate Candidate(string name, int level = 50, long realmPoints = 0,
            eRealm realm = eRealm.Albion) => new(realm, name, level, realmPoints);

        [Test]
        public void RankingUsesLevelThenRealmPointsThenName()
        {
            var ranked = RealmCrownPolicy.Rank([
                Candidate("B", 50, 100),
                Candidate("A", 50, 100),
                Candidate("C", 51, 0),
                Candidate("D", 50, 200),
            ]);

            Assert.That(ranked[0].Name, Is.EqualTo("C"));
            Assert.That(ranked[1].Name, Is.EqualTo("D"));
            Assert.That(ranked[2].Name, Is.EqualTo("A"));
            Assert.That(ranked[3].Name, Is.EqualTo("B"));
        }

        [Test]
        public void RealmFilterKeepsAnotherRealmsCandidateOut()
        {
            var candidates = new[]
            {
                Candidate("AlbionOne", 50, 100, eRealm.Albion),
                Candidate("HiberniaOne", 50, 100, eRealm.Hibernia),
            };

            Assert.That(RealmCrownPolicy.BestForRealm(candidates, eRealm.Hibernia)?.Name, Is.EqualTo("HiberniaOne"));
            Assert.That(RealmCrownPolicy.BestForRealm(candidates, eRealm.Midgard), Is.Null);
        }

        [Test]
        public void FirstLoginTakesAVacantHighKingThroneAndALaterLoginDoesNotDisplaceIt()
        {
            var first = Candidate("First", 30, 1000);
            var better = Candidate("Better", 50, 10_000);

            Assert.That(RealmCrownPolicy.HighKingOnLogin(null, first)?.Name, Is.EqualTo("First"));
            Assert.That(RealmCrownPolicy.HighKingOnLogin(first, better)?.Name, Is.EqualTo("First"));
        }

        [Test]
        public void HighKingLogoutElectsTheBestOnlinePlayerOfTheRealm()
        {
            var current = Candidate("Current", 40, 500);
            var online = new[]
            {
                Candidate("Lower", 30, 1000),
                Candidate("Best", 50, 1000),
                Candidate("OtherRealm", 50, 99_000, eRealm.Midgard),
            };

            Assert.That(RealmCrownPolicy.HighKingOnLogout(current, current, online)?.Name, Is.EqualTo("Best"));
        }

        [Test]
        public void HighKingLogoutWithNoOnlinePlayersLeavesTheThroneVacant()
        {
            var current = Candidate("Last", 50, 1000);
            Assert.That(RealmCrownPolicy.HighKingOnLogout(current, current, []), Is.Null);
        }

        [Test]
        public void AnotherPlayersLogoutDoesNotVacateTheHighKing()
        {
            var current = Candidate("HighKing", 50, 1000);
            var leaving = Candidate("Other", 40, 500);

            Assert.That(RealmCrownPolicy.HighKingOnLogout(current, leaving, [leaving])?.Name, Is.EqualTo("HighKing"));
        }

        [Test]
        public void AHighKingInALoadingScreenStaysCrownedAndRemainsACandidate()
        {
            var loading = Candidate("LoadingHighKing", 50, 1000);
            var leaving = Candidate("Leaving", 40, 500);
            var online = new[] { loading, leaving, Candidate("Other", 50, 900) };

            // The session keeps a player in the online list while the client loads a new
            // region, so the same office remains and can still win a vacancy.
            Assert.That(RealmCrownPolicy.HighKingOnLogout(loading, leaving, online)?.Name,
                Is.EqualTo("LoadingHighKing"));
            Assert.That(RealmCrownPolicy.HighKingOnLogin(null, loading)?.Name, Is.EqualTo("LoadingHighKing"));
            Assert.That(RealmCrownPolicy.BestForRealm(online, eRealm.Albion)?.Name, Is.EqualTo("LoadingHighKing"));
        }

        [Test]
        public void HighKingSessionPresenceIncludesWorldEnterAndRejectsAnotherCharacter()
        {
            Assert.That(RealmCrownPolicy.IsSessionPresent(GameClient.eClientState.Playing, true), Is.True);
            Assert.That(RealmCrownPolicy.IsSessionPresent(GameClient.eClientState.WorldEnter, true), Is.True);
            Assert.That(RealmCrownPolicy.IsSessionPresent(GameClient.eClientState.Linkdead, true), Is.True);
            Assert.That(RealmCrownPolicy.IsSessionPresent(GameClient.eClientState.CharScreen, true), Is.False);
            Assert.That(RealmCrownPolicy.IsSessionPresent(GameClient.eClientState.Disconnected, true), Is.False);
            Assert.That(RealmCrownPolicy.IsSessionPresent(GameClient.eClientState.Connecting, true), Is.False);
            Assert.That(RealmCrownPolicy.IsSessionPresent(GameClient.eClientState.Playing, false), Is.False);
        }

        [Test]
        public void KingIsVacantBeforeTheRampAndTheBestBotTakesItAfterwards()
        {
            var bots = new[]
            {
                Candidate("Second", 50, 200),
                Candidate("First", 50, 100),
                Candidate("Best", 50, 300),
            };

            Assert.That(RealmCrownPolicy.KingAfterRamp(null, eRealm.Albion, bots, rampFinished: false), Is.Null);
            Assert.That(RealmCrownPolicy.KingAfterRamp(null, eRealm.Albion, bots, rampFinished: true)?.Name,
                Is.EqualTo("Best"));
            Assert.That(RealmCrownPolicy.KingAfterRamp(null, eRealm.Albion, [], rampFinished: true), Is.Null);
        }

        [Test]
        public void AnOccupiedKingThroneIsNotChallengedByANewBetterBot()
        {
            var current = Candidate("King", 50, 100);

            Assert.That(RealmCrownPolicy.KingAfterRamp(current, eRealm.Albion, [Candidate("Better", 50, 900)],
                rampFinished: true)?.Name, Is.EqualTo("King"));
        }

        [Test]
        public void AKingThatChangesRegionStaysKing()
        {
            var king = Candidate("King", 50, 300);
            var registered = new[] { king, Candidate("Better", 50, 900) };

            // An intentional move keeps the bot in the registry, so the throne is not
            // re-ranked until an assignment change or a real removal.
            Assert.That(RealmCrownPolicy.KingAfterRamp(king, eRealm.Albion, registered, rampFinished: true)?.Name,
                Is.EqualTo("King"));
        }

        [Test]
        public void AnAssignmentChangeWithoutAnOvertakeKeepsTheKing()
        {
            var king = Candidate("King", 50, 300);
            var active = new[] { king, Candidate("Other", 50, 200) };

            Assert.That(RealmCrownPolicy.KingAfterAssignment(eRealm.Albion, active)?.Name, Is.EqualTo("King"));
        }

        [Test]
        public void AnAssignmentChangeWithAnOvertakeCrownsTheNewBestBot()
        {
            var king = Candidate("King", 50, 300);
            var active = new[] { king, Candidate("Challenger", 50, 400) };

            Assert.That(RealmCrownPolicy.KingAfterAssignment(eRealm.Albion, active)?.Name, Is.EqualTo("Challenger"));
        }

        [Test]
        public void ARemovedKingIsReplacedByTheBestRemainingBot()
        {
            var king = Candidate("King", 50, 300);
            var active = new[] { Candidate("Successor", 50, 200), Candidate("Lower", 40, 900) };

            Assert.That(RealmCrownPolicy.KingAfterRemoval(king, king, eRealm.Albion, active)?.Name,
                Is.EqualTo("Successor"));
            Assert.That(RealmCrownPolicy.KingAfterRemoval(king, king, eRealm.Albion, []), Is.Null);
        }
    }
}
