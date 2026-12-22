using System.Collections.Generic;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-21: one camp target search proves each candidate once and at most twelve candidates.</summary>
    [TestFixture]
    public class UT_AutonomousCampTargetRouteChecks
    {
        [Test]
        public void ACandidateIsProvedOnlyOncePerSearch()
        {
            var checks = new AutonomousCampTargetRouteChecks();
            int proofs = 0;
            bool Prove() { proofs++; return false; }

            for (int pass = 0; pass < 3; pass++)
                Assert.That(checks.IsReachable(7, Prove), Is.False);

            Assert.That(proofs, Is.EqualTo(1));
            Assert.That(checks.Checks, Is.EqualTo(1));
        }

        [Test]
        public void AReachableResultIsReusedToo()
        {
            var checks = new AutonomousCampTargetRouteChecks();
            int proofs = 0;
            Assert.That(checks.IsReachable(3, () => { proofs++; return true; }), Is.True);
            Assert.That(checks.IsReachable(3, () => { proofs++; return false; }), Is.True);
            Assert.That(proofs, Is.EqualTo(1));
        }

        [Test]
        public void NoMoreThanTwelveCandidatesAreProvedInOneSearch()
        {
            var checks = new AutonomousCampTargetRouteChecks();
            var proved = new List<ushort>();
            for (ushort id = 1; id <= 40; id++)
            {
                ushort candidate = id;
                checks.IsReachable(candidate, () => { proved.Add(candidate); return false; });
            }

            Assert.That(proved, Has.Count.EqualTo(AutonomousCampTargetRouteChecks.MaxChecksPerSearch));
            Assert.That(proved[0], Is.EqualTo(1), "the candidates are proved in the caller's order");
            Assert.That(checks.IsReachable(41, () => true), Is.False, "a candidate past the budget waits for the next turn");
        }

        [Test]
        public void AReachableCandidateWithinTheBudgetIsFound()
        {
            var checks = new AutonomousCampTargetRouteChecks();
            for (ushort id = 1; id <= 11; id++)
                checks.IsReachable(id, () => false);
            Assert.That(checks.IsReachable(12, () => true), Is.True);
        }

        [Test]
        public void NoNewProofStartsAfterTheSearchTimeIsSpent()
        {
            long now = 1_000;
            var checks = new AutonomousCampTargetRouteChecks(() => now);
            Assert.That(checks.IsReachable(1, () => { now += 60; return false; }), Is.False);
            Assert.That(checks.IsReachable(2, () => { now += 60; return false; }), Is.False, "started at 60 ms, so it finishes");
            int proofs = 0;
            Assert.That(checks.IsReachable(3, () => { proofs++; return true; }), Is.False, "120 ms spent");
            Assert.That(proofs, Is.EqualTo(0));
            Assert.That(checks.Checks, Is.EqualTo(2));
        }

        [Test]
        public void AKnownResultIsStillAnsweredAfterTheTimeIsSpent()
        {
            long now = 0;
            var checks = new AutonomousCampTargetRouteChecks(() => now);
            checks.IsReachable(1, () => { now += 500; return true; });
            Assert.That(checks.IsReachable(1, () => false), Is.True);
        }

        [Test]
        public void ReachedCountsOnlyNewProofsThatFoundARoute()
        {
            var checks = new AutonomousCampTargetRouteChecks();
            checks.IsReachable(1, () => false);
            checks.IsReachable(2, () => true);
            checks.IsReachable(2, () => true);
            Assert.That(checks.Reached, Is.EqualTo(1));
            Assert.That(checks.Checks, Is.EqualTo(2));
        }

        [Test]
        public void TheFloorStepIsTriedOnlyAfterTwoFailedProofsAndNoSuccess()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousCampTargetRouteChecks.ShouldTryFloorStep(2, 0, false, false, 100, 0), Is.True);
                Assert.That(AutonomousCampTargetRouteChecks.ShouldTryFloorStep(1, 0, false, false, 100, 0), Is.False, "one failure");
                Assert.That(AutonomousCampTargetRouteChecks.ShouldTryFloorStep(3, 1, false, false, 100, 0), Is.False, "one reached");
                Assert.That(AutonomousCampTargetRouteChecks.ShouldTryFloorStep(2, 0, true, false, 100, 0), Is.False, "fighting");
                Assert.That(AutonomousCampTargetRouteChecks.ShouldTryFloorStep(2, 0, false, true, 100, 0), Is.False, "dungeon");
                Assert.That(AutonomousCampTargetRouteChecks.ShouldTryFloorStep(2, 0, false, false, 100, 101), Is.False, "too soon");
            });
        }

        [Test]
        public void AFailedRouteIsRememberedOnlyBrieflyWhileBothStayPut()
        {
            Vector3 origin = new(554470, 562177, 5100);
            Vector3 target = new(555000, 562600, 5100);
            var failed = new AutonomousCampTargetRouteChecks.FailedTargetRoute(
                1_000, 100, 5, 5, origin, target);

            bool Delayed(long tick, ushort region, int originZone, int targetZone,
                Vector3 from, Vector3 to) =>
                AutonomousCampTargetRouteChecks.ShouldDelayRetry(
                    failed, tick, region, originZone, targetZone, from, to);

            Assert.Multiple(() =>
            {
                Assert.That(Delayed(1_000, 100, 5, 5, origin, target), Is.True);
                Assert.That(Delayed(6_999, 100, 5, 5, origin, target), Is.True);
                Assert.That(Delayed(7_000, 100, 5, 5, origin, target), Is.False,
                    "A stationary unreachable NPC gets a fresh route check after six seconds");
                Assert.That(Delayed(999, 100, 5, 5, origin, target), Is.False,
                    "A clock reset cannot preserve stale failures");
                Assert.That(Delayed(2_000, 100, 5, 5, origin + new Vector3(500, 0, 0), target), Is.True,
                    "An ordinary short camp patrol should not re-probe the same failed path each scan");
                Assert.That(Delayed(2_000, 100, 5, 5, origin + new Vector3(513, 0, 0), target), Is.False);
                Assert.That(Delayed(2_000, 100, 5, 5, origin, target + new Vector3(65, 0, 0)), Is.False);
                Assert.That(Delayed(2_000, 101, 5, 5, origin, target), Is.False);
                Assert.That(Delayed(2_000, 100, 6, 5, origin, target), Is.False);
                Assert.That(Delayed(2_000, 100, 5, 6, origin, target), Is.False);
            });
        }
    }
}
