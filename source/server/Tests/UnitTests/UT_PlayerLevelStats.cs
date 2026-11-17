using System.Collections.Generic;
using NUnit.Framework;
using DOL.GS;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-17: the attribute points of the levels.</summary>
    [TestFixture]
    public class UT_PlayerLevelStats
    {
        [Test]
        public void APaladinFromOneToFiftyGets45Constitution23PietyAnd15Strength()
        {
            var gains = PlayerLevelStats.Gains(1, 50, eStat.CON, eStat.PIE, eStat.STR);
            Assert.That(gains[eStat.CON], Is.EqualTo(45));
            Assert.That(gains[eStat.PIE], Is.EqualTo(23));
            Assert.That(gains[eStat.STR], Is.EqualTo(15));
            Assert.That(gains, Has.Count.EqualTo(3));
        }

        [Test]
        public void TheGainsStartAtLevelSixAndFollowTheOnesAlreadyHad()
        {
            Assert.That(PlayerLevelStats.Gains(1, 5, eStat.CON, eStat.PIE, eStat.STR), Is.Empty);
            Assert.That(PlayerLevelStats.Gains(5, 6, eStat.CON, eStat.PIE, eStat.STR),
                Is.EquivalentTo(new Dictionary<eStat, int> { [eStat.CON] = 1, [eStat.PIE] = 1, [eStat.STR] = 1 }));
            var split = PlayerLevelStats.Gains(1, 30, eStat.CON, eStat.PIE, eStat.STR);
            var rest = PlayerLevelStats.Gains(30, 50, eStat.CON, eStat.PIE, eStat.STR);
            var all = PlayerLevelStats.Gains(1, 50, eStat.CON, eStat.PIE, eStat.STR);
            foreach (var stat in all.Keys)
                Assert.That(split[stat] + rest.GetValueOrDefault(stat), Is.EqualTo(all[stat]), stat.ToString());
        }

        [Test]
        public void AClassWithoutRolesGainsNothingAndTwoRolesOnOneStatAdd()
        {
            Assert.That(PlayerLevelStats.Gains(1, 50, eStat.UNDEFINED, eStat.UNDEFINED, eStat.UNDEFINED), Is.Empty);
            Assert.That(PlayerLevelStats.Gains(1, 8, eStat.STR, eStat.STR, eStat.UNDEFINED)[eStat.STR], Is.EqualTo(3 + 2));
        }

        [TestCase(45, 45, 0)]
        [TestCase(45, 0, 45)]
        [TestCase(23, 30, 0)]
        [TestCase(15, 14, 1)]
        public void OnlyWhatIsMissingIsGiven(int due, int rose, int expected) =>
            Assert.That(PlayerLevelStats.Missing(due, rose), Is.EqualTo(expected));

        [TestCase(50, true, 5)]
        [TestCase(5, true, 5)]
        [TestCase(3, true, 3)]
        [TestCase(50, false, 50)]
        [TestCase(12, false, 12)]
        public void ABaseClassIsTakenOnlyToLevelFive(int requested, bool baseClass, int expected) =>
            Assert.That(DOL.GS.Commands.SetLevelCommandHandler.TargetLevel(requested, baseClass), Is.EqualTo(expected));
    }
}
