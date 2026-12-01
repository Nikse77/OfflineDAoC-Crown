using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-01: a zone-step search stops at its time budget and resumes on the next AI
    /// turn, so a long border search cannot block the game loop. The clock is injected for the test.
    /// The budget starts at the first candidate: route preparation is never charged to it, so every
    /// slice that reaches a candidate tries at least one.
    /// </summary>
    [TestFixture]
    public class UT_ZoneStepBudget
    {
        [Test]
        public void PreparationIsFreeAndTheDeadlineStartsAtTheFirstCandidate()
        {
            long now = 100;
            var budget = new AutonomousZoneItinerary.ZoneStepBudget(50, () => now);

            Assert.That(budget.ShouldStop(), Is.False);
            Assert.That(budget.Deferred, Is.False);

            now = 10_000;
            Assert.That(budget.ShouldStop(), Is.False, "preparation before the first candidate is never charged");

            budget.StartClock();
            Assert.That(budget.ShouldStop(), Is.False);
            Assert.That(budget.Deferred, Is.False);

            now = 10_049;
            Assert.That(budget.ShouldStop(), Is.False);

            now = 10_050;
            Assert.That(budget.ShouldStop(), Is.True);
            Assert.That(budget.Deferred, Is.True);

            now = 20_000;
            Assert.That(budget.ShouldStop(), Is.True, "once deferred it stays deferred for this search");
        }

        [Test]
        public void StartingTheClockAgainDoesNotExtendTheBudget()
        {
            long now = 500;
            var budget = new AutonomousZoneItinerary.ZoneStepBudget(50, () => now);
            budget.StartClock();

            now = 525;
            budget.StartClock();

            now = 550;
            Assert.That(budget.ShouldStop(), Is.True);
        }
    }
}
