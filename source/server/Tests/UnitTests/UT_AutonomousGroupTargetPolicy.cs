using System;
using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_AutonomousGroupTargetPolicy
    {
        [TestCase(2, 1)] [TestCase(3, 1)] [TestCase(4, 2)] [TestCase(5, 2)]
        [TestCase(6, 2)] [TestCase(7, 3)] [TestCase(8, 3)]
        public void ExactRequestedGroupSizeMapping(int size, int bonus)
        {
            Assert.That(AutonomousGroupTargetPolicy.PreferredBonus(size), Is.EqualTo(bonus));
            Assert.That(AutonomousGroupTargetPolicy.SelectAvailableLevel(Enumerable.Range(1, 58), 10, size), Is.EqualTo(10 + bonus));
            foreach (int seed in Enumerable.Range(0, 20))
                Assert.That(AutonomousBotGroupCoordinator.RollPreferredLevelBonus(size, new Random(seed)), Is.InRange(3, 10));
        }

        // The RvR parties keep their window: +3 up to +bonus at every level, no level above it (owner 2026-11-17: PvE changes
        // never touch the RvR logic).
        [Test] public void FixedEightManTargetsStayBetweenPlusThreeAndPlusTen()
        {
            Assert.That(AutonomousGroupTargetPolicy.SelectFixedEightManLevel(new[] { 10, 12, 13, 16, 21 }, 10, 6),
                Is.EqualTo(16));
            Assert.That(AutonomousGroupTargetPolicy.SelectFixedEightManLevel(new[] { 10, 12, 21 }, 10, 10),
                Is.Zero);
            Assert.That(AutonomousGroupTargetPolicy.SelectFixedEightManLevel(new[] { 1, 4, 8 }, 1, 10), Is.EqualTo(8));
            Assert.That(AutonomousGroupTargetPolicy.SelectFixedEightManLevel(new[] { 50, 53, 61 }, 50, 10), Is.EqualTo(53));
            Assert.That(AutonomousGroupTargetPolicy.SelectFixedEightManLevel(new[] { 50, 61 }, 50, 10), Is.Zero);
        }

        [Test] public void APveGroupTakesTheHighestLevelOfItsWindowThenOneAboveButNeverMore()
        {
            // Average 12, window 12-13: the highest inside it.
            Assert.That(AutonomousGroupTargetPolicy.SelectPveGroupLevel(new[] { 10, 12, 13, 15, 20 }, 12, 6), Is.EqualTo(13));
            // Nothing inside the window: the level one above it (14) is taken, nothing farther.
            Assert.That(AutonomousGroupTargetPolicy.SelectPveGroupLevel(new[] { 10, 11, 14 }, 12, 6), Is.EqualTo(14));
            Assert.That(AutonomousGroupTargetPolicy.SelectPveGroupLevel(new[] { 10, 11, 15 }, 12, 6), Is.EqualTo(AutonomousGroupTargetPolicy.NoLevel));
        }

        // Owner 2026-11-18: a PvE group's camp is never more than 3 levels above the group's average, the rolled bonus notwithstanding.
        [Test] public void ACampIsNeverMoreThanThreeLevelsAboveTheGroupAverage()
        {
            for (int average = 1; average <= 60; average++)
            for (int bonus = 3; bonus <= 10; bonus++)
            {
                (int minimum, int maximum) = AutonomousGroupTargetPolicy.LevelWindow(average, bonus);
                Assert.That(maximum, Is.LessThanOrEqualTo(average + 3), $"average {average} bonus {bonus}");
                Assert.That(AutonomousGroupTargetPolicy.IsInWindowOrOneAbove(average + 4, average, bonus), Is.False);
                int[] levels = Enumerable.Range(0, 80).ToArray();
                int chosen = AutonomousGroupTargetPolicy.SelectPveGroupLevel(levels, average, bonus);
                Assert.That(chosen, Is.LessThanOrEqualTo(average + 3));
            }
            // At average 30 the window is exactly +3 and the level above it (34) is no fallback.
            Assert.That(AutonomousGroupTargetPolicy.SelectPveGroupLevel(new[] { 30, 32, 34, 41 }, 30, 10), Is.EqualTo(AutonomousGroupTargetPolicy.NoLevel));
            Assert.That(AutonomousGroupTargetPolicy.SelectPveGroupLevel(new[] { 30, 33, 34 }, 30, 10), Is.EqualTo(33));
        }

        // Owner 2026-11-17: up to level 10 the monsters have the group's level, then the difference grows evenly to level 30.
        [TestCase(1, 6, 0, 0)] [TestCase(2, 6, 1, 1)] [TestCase(3, 10, 2, 2)] [TestCase(4, 10, 3, 3)]
        [TestCase(5, 10, 4, 4)] [TestCase(6, 10, 6, 6)] [TestCase(10, 10, 10, 10)]
        [TestCase(12, 6, 12, 13)] [TestCase(12, 10, 12, 13)]
        [TestCase(14, 6, 15, 15)] [TestCase(14, 10, 15, 16)]
        [TestCase(15, 6, 16, 17)] [TestCase(15, 10, 16, 18)]
        [TestCase(18, 6, 19, 20)] [TestCase(18, 10, 19, 21)]
        [TestCase(20, 6, 22, 23)] [TestCase(20, 10, 22, 23)]
        [TestCase(22, 6, 24, 25)] [TestCase(22, 10, 24, 25)]
        [TestCase(25, 6, 27, 28)] [TestCase(25, 10, 27, 28)]
        [TestCase(28, 6, 31, 31)] [TestCase(28, 10, 31, 31)]
        [TestCase(30, 6, 33, 33)] [TestCase(30, 10, 33, 33)]
        [TestCase(40, 6, 43, 43)] [TestCase(40, 10, 43, 43)]
        public void TheLevelWindowGrowsFromTheGroupsOwnLevelToTheFullWindow(int average, int bonus, int minimum, int maximum)
        {
            Assert.That(AutonomousGroupTargetPolicy.LevelWindow(average, bonus), Is.EqualTo((minimum, maximum)));
        }

        [Test] public void AGroupOfLevelOneTakesLevelOneMonstersAndOneAboveWhenThereAreNone()
        {
            Assert.That(AutonomousGroupTargetPolicy.SelectPveGroupLevel(new[] { 0, 1, 4, 8 }, 1, 10), Is.EqualTo(0));
            Assert.That(AutonomousGroupTargetPolicy.SelectPveGroupLevel(new[] { 1, 2, 4, 8 }, 1, 10), Is.EqualTo(1));
            Assert.That(AutonomousGroupTargetPolicy.SelectPveGroupLevel(new[] { 3, 4, 8 }, 1, 10), Is.EqualTo(AutonomousGroupTargetPolicy.NoLevel));
            Assert.That(AutonomousGroupTargetPolicy.IsInWindowOrOneAbove(0, 1, 10), Is.True);
            Assert.That(AutonomousGroupTargetPolicy.IsInWindowOrOneAbove(1, 1, 10), Is.True);
            Assert.That(AutonomousGroupTargetPolicy.IsInWindowOrOneAbove(2, 1, 10), Is.False);
        }

        [Test] public void ABonusBelowThreeOrAboveTenIsClampedAndTheWindowNeverShrinksBelowItsMinimum()
        {
            Assert.That(AutonomousGroupTargetPolicy.LevelWindow(30, 0), Is.EqualTo((33, 33)));
            Assert.That(AutonomousGroupTargetPolicy.LevelWindow(30, 99), Is.EqualTo((33, 33)));
            Assert.That(AutonomousGroupTargetPolicy.RampFactor(10), Is.Zero);
            Assert.That(AutonomousGroupTargetPolicy.RampFactor(30), Is.EqualTo(1));
            Assert.That(AutonomousGroupTargetPolicy.RampFactor(20), Is.EqualTo(0.5).Within(1e-9));
        }

        [TestCase(1)] [TestCase(16)] [TestCase(21)] [TestCase(23)] [TestCase(50)] [TestCase(65)] [TestCase(255)]
        public void AssignedTargetExecutionHasNoLevelOrConCeiling(int level)
        {
            Assert.That(AutonomousPveTargetPolicy.IsAssignedTarget("forest hunter", "forest hunter", level), Is.True);
            Assert.That(AutonomousPveTargetPolicy.IsAssignedTarget("forest hunter", "unrelated monster", level), Is.False);
        }

        [Test]
        public void ForestHunterIncidentAcceptsAssignedLevelAndNearbyVariants()
        {
            Assert.That(AutonomousGroupTargetPolicy.SelectFixedEightManLevel(new[] {21, 23}, 13, 8), Is.EqualTo(21));
            Assert.That(AutonomousPveTargetPolicy.IsAssignedTarget("forest hunter", "Forest Hunter", 21), Is.True);
            Assert.That(AutonomousPveTargetPolicy.IsAssignedTarget("forest hunter", "forest hunter", 23), Is.True);
            Assert.That(AutonomousPveTargetPolicy.IsAssignedTarget("", "forest hunter", 21), Is.False);
            Assert.That(AutonomousPveTargetPolicy.IsAssignedTarget("wolf nipper", "wolf nipper", 0), Is.True,
                "level 0 starter-camp creatures are real XP targets for a level 1 bot");
            Assert.That(AutonomousPveTargetPolicy.IsAssignedTarget("wolf nipper", "forest hunter", 0), Is.False);
        }

        [Test] public void MissingPreferredTargetsFallBackDownwardNotToUnkillableMobs()
        {
            Assert.That(AutonomousGroupTargetPolicy.SelectAvailableLevel(new[] { 18, 14, 12, 10 }, 10, 8), Is.EqualTo(12));
            Assert.That(AutonomousGroupTargetPolicy.SelectAvailableLevel(new[] { 18, 14, 10 }, 10, 8), Is.EqualTo(10));
            Assert.That(AutonomousGroupTargetPolicy.SelectAvailableLevel(new[] { 14, 18 }, 10, 8), Is.Zero);
            Assert.That(AutonomousGroupTargetPolicy.SelectAvailableLevel(Array.Empty<int>(), 10, 8), Is.Zero);
        }

        [Test] public void WipesLowerActualFallbackTargetRatherThanUnusedNominalTarget()
        {
            int penalty = AutonomousGroupTargetPolicy.PenaltyAfterWipe(10, 8, 0, 10);
            Assert.That(AutonomousGroupTargetPolicy.PreferredLevel(10, 8, penalty), Is.EqualTo(9));
            Assert.That(AutonomousGroupTargetPolicy.SelectAvailableLevel(new[] { 8, 9, 10, 13 }, 10, 8, penalty), Is.EqualTo(9));
            penalty = AutonomousGroupTargetPolicy.PenaltyAfterWipe(10, 8, penalty, 9);
            Assert.That(AutonomousGroupTargetPolicy.SelectAvailableLevel(new[] { 8, 9, 10 }, 10, 8, penalty), Is.EqualTo(8));
        }

        [Test] public void ImpossibleDeathCeilingUsesSafestNonGreyCandidateWithoutRaisingInitialCap()
        {
            // Caller supplies already-filtered XP-bearing levels; L1 has no green alternative.
            int selected = AutonomousGroupTargetPolicy.SelectAvailableLevel(new[] { 1, 2, 5 }, 1, 2, 10);
            Assert.That(selected, Is.EqualTo(1));
            Assert.That(AutonomousPveTargetPolicy.IsAssignedTarget("frog", "frog", selected), Is.True);
            // Recovery restricts the next goal selection, not self-defense or
            // execution of another level of the already assigned monster.
            Assert.That(AutonomousPveTargetPolicy.IsAssignedTarget("frog", "frog", 2), Is.True);
        }

        [Test] public void SharedPlanningLevelDoesNotImposeAnotherCombatCeiling()
        {
            var shared = new AutonomousBotGroupCoordinator.SharedCamp("camp", "frog", "zone", 200, 1, 2, 3, true, false, 9);
            Assert.That(shared.TargetLevel, Is.EqualTo(9));
            foreach (int level in new[] {1, 9, 10, 14, 255})
                Assert.That(AutonomousPveTargetPolicy.IsAssignedTarget(shared.MonsterName, "frog", level), Is.True);
        }

        [Test] public void AllLevelsAndGroupSizesStepDownUntilOnlyNonGreyFloorRemains()
        {
            for (int average = 1; average <= 50; average++)
            for (int size = 2; size <= 8; size++)
            {
                int[] levels = Enumerable.Range(1, 60).Where(level =>
                    ConLevels.GetConColor(ConLevels.GetConLevel(average, level)) > ConColor.GREY).ToArray();
                int penalty = 0;
                int selected = AutonomousGroupTargetPolicy.SelectAvailableLevel(levels, average, size, penalty);
                Assert.That(selected, Is.EqualTo(average + AutonomousGroupTargetPolicy.PreferredBonus(size)));
                for (int wipe = 0; wipe < 50; wipe++)
                {
                    penalty = AutonomousGroupTargetPolicy.PenaltyAfterWipe(average, size, penalty, selected);
                    int next = AutonomousGroupTargetPolicy.SelectAvailableLevel(levels, average, size, penalty);
                    Assert.That(next, Is.LessThanOrEqualTo(selected));
                    if (selected > levels.Min()) Assert.That(next, Is.LessThan(selected));
                    Assert.That(AutonomousPveTargetPolicy.IsAssignedTarget("frog", "frog", next), Is.True);
                    selected = next;
                }
            }
        }
    }
}
