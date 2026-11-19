using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-19: the bounty points of a kill and the streak that makes a victim worth more.</summary>
    [TestFixture]
    public class UT_BountyHunt
    {
        [TestCase(50, 11)]
        [TestCase(49, 10)]
        [TestCase(40, 9)]
        [TestCase(30, 7)]
        [TestCase(20, 5)]
        [TestCase(1, 1)]
        public void TheBaseIsOnePlusAFifthOfTheLevel(int level, int expected) =>
            Assert.That(BountyHunt.BaseValue(level), Is.EqualTo(expected));

        [TestCase(0, 11)]
        [TestCase(1, 11)]
        [TestCase(2, 33)]
        [TestCase(5, 66)]
        [TestCase(10, 121)]
        [TestCase(20, 231)]
        [TestCase(50, 561)]
        [TestCase(100, 1111)]
        public void AVictimWithAStreakOfTwoOrMoreIsWorthTheBasePlusTheBaseForEveryKill(int streak, long expected) =>
            Assert.That(BountyHunt.ValueOf(50, streak), Is.EqualTo(expected));

        [Test]
        public void ThereIsNoCeilingOnTheStreak() =>
            Assert.That(BountyHunt.ValueOf(50, 10_000), Is.EqualTo(11L + 10_000L * 11L));

        [Test]
        public void OnlyALevelFiftyKillingALevelFiftyOfAnotherRealmEarnsOutsideTheBattlegrounds()
        {
            Assert.That(BountyHunt.Qualifies(50, 50, eRealm.Albion, eRealm.Midgard, false), Is.True);
            Assert.That(BountyHunt.Qualifies(49, 50, eRealm.Albion, eRealm.Midgard, false), Is.False, "killer under 50");
            Assert.That(BountyHunt.Qualifies(50, 49, eRealm.Albion, eRealm.Midgard, false), Is.False, "victim under 50");
            Assert.That(BountyHunt.Qualifies(50, 50, eRealm.Albion, eRealm.Albion, false), Is.False, "same realm");
            Assert.That(BountyHunt.Qualifies(50, 50, eRealm.Albion, eRealm.None, false), Is.False, "a monster");
            Assert.That(BountyHunt.Qualifies(50, 50, eRealm.Albion, eRealm.Hibernia, true), Is.False, "battleground");
        }

        [Test]
        public void ASecondKillInsideTheWindowIsWorthNothing()
        {
            long window = 300_000;
            Assert.That(BountyHunt.IsWorthKilling(-1, 1_000, window), Is.True, "never died");
            Assert.That(BountyHunt.IsWorthKilling(1_000, 1_000 + window - 1, window), Is.False);
            Assert.That(BountyHunt.IsWorthKilling(1_000, 1_000 + window, window), Is.True);
        }

        [TestCase(11L, false, false, 11L)]
        [TestCase(11L, true, false, 11L)]
        [TestCase(33L, true, false, 34L)]
        [TestCase(121L, true, false, 127L)]
        [TestCase(121L, false, true, 124L)]
        [TestCase(121L, true, true, 127L)]
        public void TheKeepBonusAddsAWholeNumberOfPoints(long value, bool five, bool three, long expected) =>
            Assert.That(BountyHunt.WithKeepBonus(value, five, three), Is.EqualTo(expected));

        [TestCase(1, 0, true)]
        [TestCase(5, 4, true)]
        [TestCase(5, 5, false)]
        [TestCase(3, 5, false)]
        [TestCase(0, 0, false)]
        public void OnlyALongerStreakIsANewRecord(int streak, int best, bool expected) =>
            Assert.That(BountyHunt.IsNewRecord(streak, best), Is.EqualTo(expected));

        [Test]
        public void TheMostWantedAreTheMostValuableFirstThenTheLongestStreakThenByName()
        {
            WantedEntry E(string name, int streak, long value) => new(name, eRealm.Albion, "Cleric", false, streak, value, true, "Emain Macha");

            var ranked = WantedList.Rank(new[] { E("Zed", 5, 66), E("Bea", 5, 66), E("Cal", 10, 121), E("Dan", 2, 33), E("Eve", 5, 66) }, 4);

            Assert.That(ranked.Select(entry => entry.Name), Is.EqualTo(new[] { "Cal", "Bea", "Eve", "Zed" }));
        }
    }
}
