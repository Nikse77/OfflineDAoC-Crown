using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-10: the bonuses of the level 50 set the Realm Quartermaster sells.</summary>
    [TestFixture]
    public class UT_QuartermasterPlan
    {
        private static QuartermasterPlan.Line[][] Plan(eProperty? mana = eProperty.Intelligence, bool power = true)
        {
            var targets = QuartermasterPlan.TargetsFor(eProperty.Intelligence, eProperty.Constitution, eProperty.Dexterity, mana, power);
            return QuartermasterPlan.Distribute(targets, 14).Select(piece => piece.ToArray()).ToArray();
        }

        [TestCase(75, 15, new[] { 15, 15, 15, 15, 15 })]
        [TestCase(26, 7, new[] { 7, 7, 6, 6 })]
        [TestCase(26, 9, new[] { 9, 9, 8 })]
        [TestCase(0, 7, new int[0])]
        public void ATotalIsSplitInEqualParts(int total, int chunk, int[] expected) =>
            Assert.That(QuartermasterPlan.Split(total, chunk), Is.EqualTo(expected));

        [Test]
        public void NoPieceCarriesMoreThanTenLinesOrTheSameBonusTwice()
        {
            foreach (var piece in Plan())
            {
                Assert.That(piece.Length, Is.LessThanOrEqualTo(QuartermasterPlan.MaxLines));
                Assert.That(piece.Select(line => line.Property).Distinct().Count(), Is.EqualTo(piece.Length));
            }
        }

        [Test]
        public void TheSetReachesEveryItemCapOfLevelFifty()
        {
            var plan = Plan();
            Assert.That(QuartermasterPlan.TotalOf(plan, eProperty.Intelligence), Is.EqualTo(75));
            Assert.That(QuartermasterPlan.TotalOf(plan, eProperty.IntCapBonus), Is.EqualTo(0)); // no cap-increase bonuses
            Assert.That(QuartermasterPlan.TotalOf(plan, eProperty.Constitution), Is.EqualTo(75));
            Assert.That(QuartermasterPlan.TotalOf(plan, eProperty.Strength), Is.EqualTo(75)); // a class without it gets it too
            Assert.That(QuartermasterPlan.TotalOf(plan, eProperty.MaxHealth), Is.EqualTo(200));
            Assert.That(QuartermasterPlan.TotalOf(plan, eProperty.MaxHealthCapBonus), Is.EqualTo(0));
            Assert.That(QuartermasterPlan.TotalOf(plan, eProperty.MaxMana), Is.EqualTo(26));
            Assert.That(QuartermasterPlan.TotalOf(plan, eProperty.Resist_Body), Is.EqualTo(26));
            Assert.That(QuartermasterPlan.TotalOf(plan, eProperty.Resist_Thrust), Is.EqualTo(26));
            Assert.That(QuartermasterPlan.TotalOf(plan, eProperty.AllSkills), Is.EqualTo(11));
        }

        [Test]
        public void AClassWithoutPowerGetsNoPowerLines()
        {
            var plan = Plan(null, false);
            Assert.That(QuartermasterPlan.TotalOf(plan, eProperty.MaxMana), Is.EqualTo(0));
        }

        [Test]
        public void TheStaffOfAFocusCasterHasFiftyLevelsOfFocus()
        {
            var staff = new DOL.Database.DbItemTemplate { Object_Type = (int)eObjectType.Staff };
            var lines = RealmQuartermaster.WeaponLines(new DOL.GS.PlayerClass.ClassWizard(), staff);
            Assert.That(lines, Does.Contain(new QuartermasterPlan.Line(eProperty.AllFocusLevels, 50)));
        }

        [Test]
        public void AnInstrumentHasTheInstrumentsSkillAndASwordTheMeleeOne()
        {
            var instrument = new DOL.Database.DbItemTemplate { Object_Type = (int)eObjectType.Instrument };
            var sword = new DOL.Database.DbItemTemplate { Object_Type = (int)eObjectType.SlashingWeapon };
            var minstrel = new DOL.GS.PlayerClass.ClassMinstrel();
            Assert.That(RealmQuartermaster.WeaponLines(minstrel, instrument), Does.Contain(new QuartermasterPlan.Line(eProperty.Skill_Instruments, 11)));
            Assert.That(RealmQuartermaster.WeaponLines(minstrel, sword), Does.Contain(new QuartermasterPlan.Line(eProperty.AllMeleeWeaponSkills, 11)));
        }

        [Test]
        public void TheLevelFiftyCapsAreTheCalculatorsOnes()
        {
            Assert.That(QuartermasterPlan.StatCap, Is.EqualTo(75));
            Assert.That(QuartermasterPlan.StatCapIncrease, Is.EqualTo(26));
            Assert.That(QuartermasterPlan.HitsCap, Is.EqualTo(200));
            Assert.That(QuartermasterPlan.ResistCap, Is.EqualTo(26));
            Assert.That(QuartermasterPlan.SkillCap, Is.EqualTo(11));
        }

        // Owner 2026-11-14: pieces copied from an item that was never enchanted showed 0% bonus, the others 35%.
        [Test]
        public void EveryPieceHasTheLevelFiftyBonusOfTheEnchanter()
        {
            Assert.That(QuartermasterPlan.PieceBonus, Is.EqualTo(35));
        }
    }
}
