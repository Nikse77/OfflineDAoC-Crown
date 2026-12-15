using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-15: the epic boss fight module. In the 17:24 dragon raid the casters and healers were struck while walking to
    /// their places, healers fought in melee and a Cleric spent 93% of its mana in 47 s.
    /// </summary>
    [TestFixture]
    public class UT_BossFightTactics
    {
        [TestCase(eCharacterClass.Cleric, true)]
        [TestCase(eCharacterClass.Healer, true)]
        [TestCase(eCharacterClass.Druid, true)]
        [TestCase(eCharacterClass.Friar, false)]
        [TestCase(eCharacterClass.Shaman, false)]
        [TestCase(eCharacterClass.Wizard, false)]
        public void TheMainHealersAreClericHealerAndDruid(eCharacterClass characterClass, bool expected) =>
            Assert.That(BossFightTactics.IsMainHealer(characterClass), Is.EqualTo(expected));

        [TestCase(false, true, false, false)]   // no boss fight: the ordinary rules
        [TestCase(true, false, false, false)]   // a melee class keeps its weapon
        [TestCase(true, true, false, true)]     // a caster or healer never swings
        [TestCase(true, true, true, false)]     // a distance weapon (a Bard's instrument) is not melee
        public void CastersAndHealersNeverFightInMelee(bool boss, bool keeper, bool distance, bool refused) =>
            Assert.That(BossFightTactics.RefusesMelee(boss, keeper, distance), Is.EqualTo(refused));

        [TestCase(499f, false, true)]
        [TestCase(500f, false, false)]
        [TestCase(200f, true, false)]           // a cast is not broken by a step
        public void TooNearTheBossStepsBack(float distance, bool casting, bool expected) =>
            Assert.That(BossFightTactics.NeedsStepBack(distance, casting), Is.EqualTo(expected));

        [Test]
        public void TheStepBackGoesStraightAwayTo800()
        {
            Vector2 boss = new(1000, 1000);
            Vector2 point = BossFightTactics.StepBackPoint(boss, new Vector2(1300, 1400));
            Assert.That(Vector2.Distance(point, boss), Is.EqualTo(BossFightTactics.StepBackTo).Within(0.5));
            Assert.That(point.X, Is.EqualTo(1000 + 800 * 0.6f).Within(0.5));
            Assert.That(point.Y, Is.EqualTo(1000 + 800 * 0.8f).Within(0.5));
            // On the boss itself: some direction, still 800 away.
            Assert.That(Vector2.Distance(BossFightTactics.StepBackPoint(boss, boss), boss), Is.EqualTo(800).Within(0.5));
        }

        [TestCase(true, 70, false, false, 0, true)]     // nobody yet
        [TestCase(true, 70, true, false, 20, true)]     // a tank before a more hurt non-tank
        [TestCase(false, 20, true, true, 70, false)]    // a non-tank never before a tank
        [TestCase(true, 50, true, true, 60, true)]      // between tanks the more hurt
        [TestCase(false, 50, true, false, 40, false)]   // between others the more hurt
        public void TheTanksAreHealedFirst(bool tank, int health, bool hasCurrent, bool currentTank, int currentHealth, bool expected) =>
            Assert.That(BossFightTactics.PrefersPatient(tank, health, hasCurrent, currentTank, currentHealth), Is.EqualTo(expected));

        [Test]
        public void TheSmallestHealThatCoversTheWoundIsChosen()
        {
            double[] amounts = { 300, 600, 450 };
            int[] costs = { 20, 40, 50 };
            Assert.Multiple(() =>
            {
                Assert.That(BossFightTactics.ChooseHeal(amounts, costs, 250), Is.EqualTo(0));
                Assert.That(BossFightTactics.ChooseHeal(amounts, costs, 400), Is.EqualTo(2));
                Assert.That(BossFightTactics.ChooseHeal(amounts, costs, 600), Is.EqualTo(1));
                Assert.That(BossFightTactics.ChooseHeal(amounts, costs, 900), Is.EqualTo(1));   // none covers: the biggest
                Assert.That(BossFightTactics.ChooseHeal(new double[] { 300, 300 }, new[] { 30, 10 }, 200), Is.EqualTo(1)); // the cheaper
                Assert.That(BossFightTactics.ChooseHeal(new double[0], new int[0], 100), Is.EqualTo(-1));
            });
        }

        [TestCase(39, true)]
        [TestCase(40, false)]
        public void AHealerStopsOnTheWayOnlyForAnEmergency(int lowest, bool expected) =>
            Assert.That(BossFightTactics.HealsOnTheWay(lowest), Is.EqualTo(expected));

        [TestCase(2, false)]
        [TestCase(3, true)]
        public void TheGroupHealNeedsThreePatients(int patients, bool expected) =>
            Assert.That(BossFightTactics.GroupHealWorthIt(patients), Is.EqualTo(expected));

        [Test]
        public void TheReservationRanksTanksFirst()
        {
            Assert.That(BossFightTactics.ReservationRank(true, 70).CompareTo(BossFightTactics.ReservationRank(false, 10)), Is.LessThan(0));
            Assert.That(BossFightTactics.ReservationRank(false, 30).CompareTo(BossFightTactics.ReservationRank(false, 40)), Is.LessThan(0));
        }

        [Test]
        public void TheHealCountsAreCleared()
        {
            var counts = new BossFightTactics.HealCounts { Instant = 1, Big = 2, Efficient = 3, Group = 4, OverTime = 5, OnTanks = 6, CoveredSkipped = 7 };
            counts.Clear();
            Assert.That(counts.Instant + counts.Big + counts.Efficient + counts.Group + counts.OverTime + counts.OnTanks + counts.CoveredSkipped, Is.Zero);
        }

        [TestCase(false, true, false)]   // still walking: the army waits
        [TestCase(false, false, true)]   // all in place
        [TestCase(true, true, true)]     // the boss already fights: attack
        public void TheArmyWaitsForThePlaces(bool bossInCombat, bool walking, bool over) =>
            Assert.That(BossFightMode.PositioningOver(bossInCombat, walking), Is.EqualTo(over));
    }
}
