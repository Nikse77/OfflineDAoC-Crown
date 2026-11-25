using DOL.Database;
using DOL.GS;
using DOL.GS.Styles;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-25: a melee stun style on a pet that attacks a healer is allowed, but only to land the stun; the bot leaves the
    /// pet at once. The style is recognised from its proc, never from its name.
    /// </summary>
    [TestFixture]
    public class UT_BotMeleeStunStyle
    {
        private static Style StyleWithProc(eSpellType type)
        {
            var spell = new Spell(new DbSpell
            {
                Name = "test",
                SpellID = 1,
                Type = type.ToString(),
                Target = "ENEMY",
                Icon = 1,
            }, 1);
            var style = new Style(new DbStyle
            {
                Name = "test",
                ID = 1,
                SpecKeyName = Specs.Sword,
                SpecLevelRequirement = 1,
            }, null);
            style.Procs.Add(new StyleProcInfo(spell, 0, 100));
            return style;
        }

        [Test]
        public void AStunStyleIsRecognised() =>
            Assert.That(BotMeleeStylePolicy.IsStunStyle(StyleWithProc(eSpellType.StyleStun)), Is.True);

        [Test]
        public void AnOrdinaryStyleIsNotAStunStyle() =>
            Assert.That(BotMeleeStylePolicy.IsStunStyle(StyleWithProc(eSpellType.DirectDamage)), Is.False);
    }
}
