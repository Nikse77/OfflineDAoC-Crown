using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>The live battleground matchmaker joins by RvR role and opens groups of one;
    /// PlanSquads pins the legacy planner.</summary>
    [TestFixture]
    public class UT_AutonomousBattlegroundSquads
    {
        private static Vector3[] Line(int count, float spacing) =>
            Enumerable.Range(0, count).Select(i => new Vector3(i * spacing, 0, 0)).ToArray();

        [Test]
        public void NearbyBotsFormPartiesOfAtMostEight()
        {
            var squads = AutonomousBattlegroundSquads.PlanSquads(Line(11, 100), 3, 8, 2_500);
            Assert.Multiple(() =>
            {
                Assert.That(squads.Select(s => s.Length), Is.EqualTo(new[] { 8, 3 }));
                Assert.That(squads.SelectMany(s => s).Distinct().Count(), Is.EqualTo(11), "nobody is in two parties");
            });
        }

        [Test]
        public void TooFewNearbyBotsStaySolo()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousBattlegroundSquads.PlanSquads(Line(2, 100), 3, 8, 2_500), Is.Empty, "two bots are too few");
                Assert.That(AutonomousBattlegroundSquads.PlanSquads(Line(3, 3_000), 3, 8, 2_500), Is.Empty, "three bots far apart");
            });
        }

        [Test]
        public void SeparateClustersFormSeparateParties()
        {
            Vector3[] positions = Line(3, 100).Concat(Line(4, 100).Select(p => p + new Vector3(20_000, 0, 0))).ToArray();
            var squads = AutonomousBattlegroundSquads.PlanSquads(positions, 3, 8, 2_500);
            Assert.That(squads.Select(s => s.OrderBy(i => i).ToArray()),
                Is.EqualTo(new[] { new[] { 0, 1, 2 }, new[] { 3, 4, 5, 6 } }));
        }

        [Test]
        public void MembersLetFarTargetsGoUnlessTheyAreFightingThem()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousBattlegroundSquads.BeyondReach(false, true, 2_500), Is.True, "too far from the leader");
                Assert.That(AutonomousBattlegroundSquads.BeyondReach(false, true, 1_000), Is.False, "close to the leader");
                Assert.That(AutonomousBattlegroundSquads.BeyondReach(true, true, 2_500), Is.False, "it is fighting this member");
                Assert.That(AutonomousBattlegroundSquads.BeyondReach(false, false, 2_500), Is.False, "the leader is down");
            });
        }

        [Test]
        public void ThePortalArrivalStopsInsideThePickupRadius() =>
            Assert.That(AutonomousBattlegroundSquads.PortalArrivalRadius,
                Is.LessThan(AutonomousRvrPickup.PickupRadius),
                "the leader stops inside the radius where a waiting member joins its formation");

        [Test]
        public void ARoleJoinsOnlyWhereTheRvRPartyStillNeedsIt()
        {
            var soloHealer = new[] { AutonomousRvrRoster.Role.Healer };
            var twoHealers = new[] { AutonomousRvrRoster.Role.Healer, AutonomousRvrRoster.Role.Healer };
            var sevenWithAllPlaces = new[]
            {
                AutonomousRvrRoster.Role.Healer, AutonomousRvrRoster.Role.Healer,
                AutonomousRvrRoster.Role.Speed, AutonomousRvrRoster.Role.Control,
                AutonomousRvrRoster.Role.Tank, AutonomousRvrRoster.Role.Attacker,
                AutonomousRvrRoster.Role.Attacker
            };
            var sevenWithoutControl = new[]
            {
                AutonomousRvrRoster.Role.Healer, AutonomousRvrRoster.Role.Healer,
                AutonomousRvrRoster.Role.Speed, AutonomousRvrRoster.Role.Tank,
                AutonomousRvrRoster.Role.Attacker, AutonomousRvrRoster.Role.Attacker,
                AutonomousRvrRoster.Role.Attacker
            };
            var paladinTankAndWarrior = new[]
            {
                AutonomousRvrRoster.Role.Healer, AutonomousRvrRoster.Role.Healer,
                AutonomousRvrRoster.Role.Speed, AutonomousRvrRoster.Role.Control,
                AutonomousRvrRoster.Role.Tank,
                AutonomousRvrRoster.Role.Tank | AutonomousRvrRoster.Role.Attacker,
                AutonomousRvrRoster.Role.Attacker
            };
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousRvrRoster.CanJoin(soloHealer, AutonomousRvrRoster.Role.Attacker, eRealm.Albion), Is.True,
                    "a healer solo still has fighter places");
                Assert.That(AutonomousRvrRoster.CanJoin(soloHealer, AutonomousRvrRoster.Role.Healer, eRealm.Albion), Is.True,
                    "the second healer place");
                Assert.That(AutonomousRvrRoster.CanJoin(twoHealers, AutonomousRvrRoster.Role.Healer, eRealm.Albion), Is.False,
                    "the healer places are full");
                Assert.That(AutonomousRvrRoster.CanJoin(sevenWithAllPlaces, AutonomousRvrRoster.Role.Attacker, eRealm.Albion), Is.True,
                    "the last attacker place");
                Assert.That(AutonomousRvrRoster.CanJoin(sevenWithAllPlaces, AutonomousRvrRoster.Role.Healer, eRealm.Albion), Is.False,
                    "a third healer");
                Assert.That(AutonomousRvrRoster.CanJoin(sevenWithoutControl, AutonomousRvrRoster.Role.Attacker, eRealm.Albion),
                    Is.False, "the eighth member must still complete the RvR places");
                Assert.That(AutonomousRvrRoster.CanJoin(sevenWithoutControl, AutonomousRvrRoster.Role.Control, eRealm.Albion),
                    Is.True, "the control place completes the party");
                Assert.That(AutonomousRvrRoster.CanJoin(paladinTankAndWarrior,
                        AutonomousRvrRoster.Role.Tank | AutonomousRvrRoster.Role.Attacker, eRealm.Albion),
                    Is.False, "a second Warrior attacker beyond the flexible place");
                Assert.That(AutonomousRvrRoster.CanJoin(paladinTankAndWarrior, AutonomousRvrRoster.Role.Attacker, eRealm.Albion),
                    Is.True, "a plain attacker still takes the last place");
                Assert.That(AutonomousRvrRoster.CanJoin(new AutonomousRvrRoster.Role[8], AutonomousRvrRoster.Role.Healer, eRealm.Albion),
                    Is.False, "a full party");
            });
        }

        [Test]
        public void TheFrontierPassLeavesTheBattlegroundWaitAlone()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousBattlegroundSquads.OwnsWait(true, false, false), Is.True, "a squad member's wait");
                Assert.That(AutonomousBattlegroundSquads.OwnsWait(false, true, true), Is.True, "a newcomer at the portal");
                Assert.That(AutonomousBattlegroundSquads.OwnsWait(false, true, false), Is.False, "another duty");
                Assert.That(AutonomousBattlegroundSquads.OwnsWait(false, false, true), Is.False,
                    "a group the battleground does not own");
                Assert.That(AutonomousBattlegroundSquads.IsBattlegroundWaitMarked(1, false), Is.True, "a newcomer's wait");
                Assert.That(AutonomousBattlegroundSquads.IsBattlegroundWaitMarked(0, true), Is.True, "a released casualty");
                Assert.That(AutonomousBattlegroundSquads.IsBattlegroundWaitMarked(0, false), Is.False, "a frontier wait");
            });
        }

        [Test]
        public void AMemberWhoChangesBracketKeepsItsBattlegroundTour()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousBattlegroundSquads.EndsTour(true, true), Is.False,
                    "a level-up or a walk to the portal keep");
                Assert.That(AutonomousBattlegroundSquads.EndsTour(false, true), Is.True, "the assignment expired");
                Assert.That(AutonomousBattlegroundSquads.EndsTour(true, false), Is.True, "no bracket fits the level");
            });
        }

        [Test]
        public void APartyAtThePortalKeepsRestingDuringAnAssaultCall()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousBattlegroundSquads.SkipsPortalRestDuringAssault(true, false), Is.True,
                    "a solo stealth released bot goes straight back");
                Assert.That(AutonomousBattlegroundSquads.SkipsPortalRestDuringAssault(true, true), Is.False,
                    "a party member recovers before the departure");
                Assert.That(AutonomousBattlegroundSquads.SkipsPortalRestDuringAssault(false, false), Is.False);
            });
        }

        [Test]
        public void AnAssignedMemberLeadsTheGroupWhenTheLeaderIsNotAssigned()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousBattlegroundSquads.ShouldPromoteAssaultLeader(true, true, false, true), Is.True,
                    "leader not assigned, a member is assigned");
                Assert.That(AutonomousBattlegroundSquads.ShouldPromoteAssaultLeader(true, true, true, true), Is.False,
                    "the leader is already assigned");
                Assert.That(AutonomousBattlegroundSquads.ShouldPromoteAssaultLeader(true, true, false, false), Is.False,
                    "no assigned member");
                Assert.That(AutonomousBattlegroundSquads.ShouldPromoteAssaultLeader(false, true, false, true), Is.False,
                    "no assault call");
                Assert.That(AutonomousBattlegroundSquads.ShouldPromoteAssaultLeader(true, false, false, true), Is.False,
                    "our own keep");
            });
        }

        [Test]
        public void AnAssaultCallSurvivesAWipedWaveForTheRegroup()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousBattlegroundWave.ParticipantStillFighting(true, false), Is.True, "alive and fighting");
                Assert.That(AutonomousBattlegroundWave.ParticipantStillFighting(true, true), Is.False, "alive but released");
                Assert.That(AutonomousBattlegroundWave.ParticipantStillFighting(false, false), Is.False, "dead");
                Assert.That(AutonomousBattlegroundWave.ParticipantsDefeated(8, 0), Is.True, "all down is still detected");
                Assert.That(AutonomousBattlegroundWave.ParticipantsDefeated(8, 1), Is.False, "one still standing");
                Assert.That(AutonomousBattlegroundWave.ParticipantsDefeated(0, 0), Is.False, "no participants");
                Assert.That(AutonomousBattlegroundWave.ShouldEndCall(false, false, 8), Is.False,
                    "all participants defeated: the call stays for the regroup");
                Assert.That(AutonomousBattlegroundWave.ShouldEndCall(false, false, 0), Is.True,
                    "no participant left in the region");
                Assert.That(AutonomousBattlegroundWave.ShouldEndCall(true, false, 8), Is.True, "keep taken");
                Assert.That(AutonomousBattlegroundWave.ShouldEndCall(false, true, 8), Is.True, "time up");
            });
        }

        [Test]
        public void AssaultCallsComeEvery5To45MinutesAndLast30()
        {
            var random = new System.Random(7);
            long[] intervals = Enumerable.Range(0, 2_000).Select(_ => AutonomousBattlegroundWave.RollCallInterval(random)).ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(intervals.Min(), Is.GreaterThanOrEqualTo(5 * 60_000L));
                Assert.That(intervals.Max(), Is.LessThanOrEqualTo(45 * 60_000L));
                Assert.That(intervals.Average() / 60_000, Is.EqualTo(25).Within(1.5), "25 minutes on average");
                Assert.That(AutonomousBattlegroundWave.AssaultCallMilliseconds, Is.EqualTo(30 * 60_000L));
                Assert.That(AutonomousBattlegroundWave.NoEligibleRetryMilliseconds, Is.EqualTo(5 * 60_000L));
            });
        }

        [Test]
        public void GamebotsReleaseInTheBattlegroundTheyStillFit()
        {
            Assert.Multiple(() =>
            {
                Assert.That(BotBattlegroundRelease.Applies(true, 252, 22), Is.True, "Thidranki, levels 20-24");
                Assert.That(BotBattlegroundRelease.Applies(true, 252, 25), Is.False, "out-levelled: the normal release");
                Assert.That(BotBattlegroundRelease.Applies(false, 252, 22), Is.False, "companions keep their own release");
                Assert.That(BotBattlegroundRelease.Applies(true, 1, 22), Is.False, "not a battleground");
                Assert.That(BotBattlegroundRelease.Applies(true, 165, 36), Is.True, "Cathal Valley, levels 36-49");
                Assert.That(BotBattlegroundRelease.Applies(true, 165, 45), Is.True, "Cathal Valley, middle level");
                Assert.That(BotBattlegroundRelease.Applies(true, 165, 49), Is.True, "Cathal Valley, upper level");
                Assert.That(BotBattlegroundRelease.Applies(true, 165, 35), Is.False, "below Cathal");
                Assert.That(BotBattlegroundRelease.Applies(true, 165, 50), Is.False, "above Cathal");
            });
        }

        [Test]
        public void ARemovedMemberMustReachThePortalBeforeJoiningAgain()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousBattlegroundSquads.MayForm(true, false), Is.False,
                    "marked and still in the field");
                Assert.That(AutonomousBattlegroundSquads.MayForm(true, true), Is.True,
                    "marked and at the portal keep");
                Assert.That(AutonomousBattlegroundSquads.MayForm(false, false), Is.True,
                    "a bot that was not removed");
            });
        }

        [Test]
        public void ABattlegroundTourRenewsInPlaceOnlyWhenNoServiceOrYieldIsDue()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousObjectiveAssignments.ShouldRenewBattlegroundInPlace(false, false, false), Is.True,
                    "the tour expired with no service due");
                Assert.That(AutonomousObjectiveAssignments.ShouldRenewBattlegroundInPlace(true, false, false), Is.False,
                    "between-task service");
                Assert.That(AutonomousObjectiveAssignments.ShouldRenewBattlegroundInPlace(false, true, false), Is.False,
                    "training, unload or dye due");
                Assert.That(AutonomousObjectiveAssignments.ShouldRenewBattlegroundInPlace(false, false, true), Is.False,
                    "a higher-level bot takes the slot");
            });
        }
    }
}
