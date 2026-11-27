using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>The live battleground matchmaker musters one to eight; PlanSquads pins the legacy planner.</summary>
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

        [TestCase(1, 4, false)]
        [TestCase(2, 4, true)]
        [TestCase(1, 2, true)]
        [TestCase(3, 7, false)]
        [TestCase(4, 7, true)]
        [TestCase(0, 0, false)]
        public void PartyFallsBackToThePortalWhenHalfAreDownOrBack(int downOrBack, int others, bool regroups) =>
            Assert.That(AutonomousBattlegroundSquads.ShouldRegroupAtPortal(downOrBack, others), Is.EqualTo(regroups));

        [Test]
        public void MusterNeedsFiveMinutesEveryMemberAndFullRecovery()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousBattlegroundSquads.MusterFinished(false, 1, 300_001, true, true), Is.True,
                    "five minutes, everyone at the portal and recovered");
                Assert.That(AutonomousBattlegroundSquads.MusterFinished(false, 1, 300_000, true, true), Is.False,
                    "one millisecond before the five minutes");
                Assert.That(AutonomousBattlegroundSquads.MusterFinished(false, 1, 300_001, false, true), Is.False,
                    "a member is not at the portal yet");
                Assert.That(AutonomousBattlegroundSquads.MusterFinished(false, 1, 300_001, true, false), Is.False,
                    "a member is not recovered");
                Assert.That(AutonomousBattlegroundSquads.MusterFinished(true, 1, 300_001, true, true), Is.False,
                    "the party already set out");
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
        public void ThePortalArrivalStopsInsideTheRegroupRadius() =>
            Assert.That(AutonomousBattlegroundSquads.PortalArrivalRadius,
                Is.LessThan(AutonomousBattlegroundSquads.RegroupRadius),
                "the leader and a waiting member must be able to complete the regroup");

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
                    "a solo released bot goes straight back");
                Assert.That(AutonomousBattlegroundSquads.SkipsPortalRestDuringAssault(true, true), Is.False,
                    "a party member recovers before the departure");
                Assert.That(AutonomousBattlegroundSquads.SkipsPortalRestDuringAssault(false, false), Is.False);
            });
        }

        [Test]
        public void AWipedPartyDoesNotWaitForTheAssaultCall()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousBattlegroundSquads.WholePartyDefeated(8, 0), Is.True, "all eight down or released");
                Assert.That(AutonomousBattlegroundSquads.WholePartyDefeated(8, 1), Is.False, "one is still standing");
                Assert.That(AutonomousBattlegroundSquads.WholePartyDefeated(1, 0), Is.True, "a party of one");
                Assert.That(AutonomousBattlegroundSquads.WholePartyDefeated(0, 0), Is.False, "no party");
                Assert.That(AutonomousBattlegroundSquads.CanStartFetchDuringCall(true, true, true), Is.True,
                    "the wiped party fetches during the call");
                Assert.That(AutonomousBattlegroundSquads.CanStartFetchDuringCall(true, false, true), Is.False,
                    "a partly standing party keeps waiting");
                Assert.That(AutonomousBattlegroundSquads.CanStartFetchDuringCall(true, false, false), Is.True,
                    "no call: the old fetch");
                Assert.That(AutonomousBattlegroundSquads.CanStartFetchDuringCall(false, false, true), Is.True,
                    "no released casualty");
            });
        }

        [Test]
        public void AnAssaultCallEndsWhenEveryParticipantIsDefeated()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousBattlegroundWave.ParticipantStillFighting(true, false), Is.True, "alive and fighting");
                Assert.That(AutonomousBattlegroundWave.ParticipantStillFighting(true, true), Is.False, "alive but released");
                Assert.That(AutonomousBattlegroundWave.ParticipantStillFighting(false, false), Is.False, "dead");
                Assert.That(AutonomousBattlegroundWave.ParticipantsDefeated(8, 0), Is.True, "all down");
                Assert.That(AutonomousBattlegroundWave.ParticipantsDefeated(8, 1), Is.False, "one still standing");
                Assert.That(AutonomousBattlegroundWave.ParticipantsDefeated(0, 0), Is.False, "no participants");
            });
        }

        [Test]
        public void AssaultCallsComeEvery30To60MinutesAndLast30()
        {
            var random = new System.Random(7);
            long[] intervals = Enumerable.Range(0, 2_000).Select(_ => AutonomousBattlegroundWave.RollCallInterval(random)).ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(intervals.Min(), Is.GreaterThanOrEqualTo(30 * 60_000L));
                Assert.That(intervals.Max(), Is.LessThanOrEqualTo(60 * 60_000L));
                Assert.That(intervals.Average() / 60_000, Is.EqualTo(45).Within(1.5), "45 minutes on average");
                Assert.That(AutonomousBattlegroundWave.AssaultCallMilliseconds, Is.EqualTo(30 * 60_000L));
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
            });
        }
    }
}
