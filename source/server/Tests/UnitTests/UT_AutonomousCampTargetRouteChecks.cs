using System.Collections.Generic;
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
    }
}
