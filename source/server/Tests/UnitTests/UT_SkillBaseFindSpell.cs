using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-17: FindSpell copies only the spell it finds, never the whole line.</summary>
    [TestFixture]
    public class UT_SkillBaseFindSpell
    {
        private const string Line = "UT FindSpell Line";
        private const int SpellId = 990_017;

        [Test]
        public void FindSpellReturnsACopyOfTheSpellOfTheLine()
        {
            var original = new Spell(new DbSpell { SpellID = SpellId, Name = "UT find spell", Type = "DirectDamage", Target = "Enemy", Damage = 10 }, 1);
            SkillBase.AddScriptedSpell(Line, original);
            var line = new SpellLine(Line, Line, "", true);

            Spell first = SkillBase.FindSpell(SpellId, line);
            Spell second = SkillBase.FindSpell(SpellId, line);

            Assert.That(first, Is.Not.Null);
            Assert.That(first.ID, Is.EqualTo(SpellId));
            Assert.That(first, Is.Not.SameAs(second), "every caller gets its own copy");
            first.Damage = 999;
            Assert.That(SkillBase.FindSpell(SpellId, line).Damage, Is.EqualTo(10), "changing a copy leaves the stored spell alone");
        }

        [Test]
        public void ASpellOutsideTheLineFallsBackToTheGlobalIndex()
        {
            var original = new Spell(new DbSpell { SpellID = SpellId + 1, Name = "UT find spell 2", Type = "DirectDamage", Target = "Enemy", Damage = 5 }, 1);
            SkillBase.AddScriptedSpell(Line + " 2", original);
            Spell found = SkillBase.FindSpell(SpellId + 1, new SpellLine(Line + " empty", Line + " empty", "", true));
            Assert.That(found, Is.Not.Null);
            Assert.That(found.ID, Is.EqualTo(SpellId + 1));
        }
    }
}
