using System.Linq;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop.Web;
using static OfflineDaoc.Dashboard.Desktop.Web.ClassSkills;

namespace DOL.UnitTests
{
    /// <summary>
    /// The CLASS SKILLS tab of the web dashboard (owner 2026-11-21): which spell lines a class gets, how a spell is shown (by its effect, never by
    /// its name) and how the levels are grouped. The database reading and the page are checked by hand.
    /// </summary>
    [TestFixture]
    public class UT_ClassSkills
    {
        private static SpellRow Spell(string line, int level, int id, string type, string target = "Self", int damage = 0, int sub = 0, string text = "") =>
            new(line, level, id, type, target, damage, sub, text);

        [Test]
        public void ALineHintedToTheClassReplacesTheLinesWithNoHint()
        {
            LineRow[] lines =
            [
                new(1, "Path", "Path", "Wind", true, 0),
                new(2, "Wizard line", "Wizard line", "Wind", false, 7),
                new(3, "Theurgist line", "Theurgist line", "Wind", false, 5),
                new(4, "Shared line", "Shared line", "Wind", false, 0),
            ];
            Assert.That(LinesOfClass(5, lines).Select(l => l.KeyName), Is.EqualTo(new[] { "Path", "Theurgist line" }));
            Assert.That(LinesOfClass(7, lines).Select(l => l.KeyName), Is.EqualTo(new[] { "Path", "Wizard line" }));
        }

        [Test]
        public void WithNoLineHintedToTheClassTheLinesWithNoHintAreTheClasses()
        {
            LineRow[] lines =
            [
                new(2, "Other class", "Other class", "Wind", false, 9),
                new(4, "Shared line", "Shared line", "Wind", false, 0),
                new(1, "Base", "Base", "Wind", true, 0),
            ];
            Assert.That(LinesOfClass(5, lines).Select(l => l.KeyName), Is.EqualTo(new[] { "Base", "Shared line" }), "the base line comes first");
        }

        [TestCase("StrengthBuff", "Self", 0, "Strength Buff (Self)")]
        [TestCase("Heal", "Group", 0, "Heal (Grp)")]
        [TestCase("Heal", "Realm", 0, "Heal (Realm)")]
        [TestCase("Heal", "Enemy", 0, "Heal")]
        [TestCase("DirectDamage", "Enemy", 11, "Direct Damage (Cold)")]
        [TestCase("Bolt", "Enemy", 13, "Bolt (Heat)")]
        [TestCase("DirectDamage", "Enemy", 99, "Direct Damage")]
        [TestCase("HealOverTime", "Group", 0, "Heal over Time (Grp)")]
        [TestCase("StrengthConstitutionBuff", "Realm", 0, "Strength/Constitution Buff (Realm)")]
        [TestCase("CureNearsightCustom", "Realm", 0, "Cure Nearsight (Realm)")]
        [TestCase("PowerRegenBuff", "Group", 0, "Power Regen Buff (Grp)")]
        [TestCase("AFHitsBuff", "Self", 0, "AF Hits Buff (Self)")]
        public void ASpellIsShownByItsTypeItsElementAndWhoItReaches(string type, string target, int damage, string expected) =>
            Assert.That(Effect(Spell("line", 1, 1, type, target, damage)), Is.EqualTo(expected));

        [Test]
        public void AProcIsShownWithTheEffectOfTheSpellItCasts()
        {
            SpellRow proc = Spell("line", 8, 1, "OffensiveProc", "Self", sub: 2);
            SpellRow cast = Spell("", 0, 2, "Heal", "Group");
            Assert.That(Effect(proc, cast), Is.EqualTo("Offensive Proc (Self): Heal (Grp)"));
            Assert.That(Effect(proc), Is.EqualTo("Offensive Proc (Self)"), "with no spell found, the proc alone");
        }

        [Test]
        public void TheSpellsOfALineAreGroupedByEffectWithTheirLevelsInOrder()
        {
            SpellRow[] spells =
            [
                Spell("Line", 9, 3, "Heal"), Spell("Line", 4, 1, "Heal"), Spell("Line", 15, 5, "Heal", "Group"),
                Spell("Line", 6, 2, "CurePoison", "Enemy"), Spell("Line", 25, 6, "Heal", "Group", text: "Heals the group"),
            ];
            var effects = Effects(spells, _ => null);
            Assert.That(effects.Select(e => e.Effect), Is.EqualTo(new[] { "Heal (Self)", "Cure Poison", "Heal (Grp)" }), "the first level orders the effects");
            Assert.That(effects[0].Levels.Select(l => l.Level), Is.EqualTo(new[] { 4, 9 }));
            Assert.That(effects[2].Levels.Select(l => l.Level), Is.EqualTo(new[] { 15, 25 }));
            Assert.That(effects[2].Levels[1].Description, Is.EqualTo("Heals the group"));
        }

        [Test]
        public void ASpecAppearsWithItsLinesAndAnEmptyOneIsLeftOut()
        {
            SpecRow[] specs = [new("Wind", "Wind Magic"), new("Empty", "Nothing")];
            LineRow[] lines = [new(1, "Path", "Path of Air", "Wind", true, 0), new(2, "Vap", "Vapormancy", "Wind", false, 0), new(3, "X", "X", "Empty", false, 0)];
            SpellRow[] spells = [Spell("Path", 5, 1, "CombatSpeedBuff", "Realm"), Spell("Vap", 4, 2, "Mesmerize", "Enemy"), Spell("Other", 1, 3, "Heal")];
            var build = Build(5, specs, lines, spells, _ => null);
            Assert.That(build, Has.Count.EqualTo(1));
            Assert.That(build[0].Name, Is.EqualTo("Wind Magic"));
            Assert.That(build[0].Lines.Select(l => (l.Name, l.IsBase)), Is.EqualTo(new[] { ("Path of Air", true), ("Vapormancy", false) }));
        }

        [Test]
        public void TheRealmsOfTheServerHaveTheirClasses()
        {
            Assert.That(OfflineDaoc.Launcher.BotCharacterGenerator.ClassesOf(1).Select(c => c.Name), Does.Contain("Theurgist"));
            Assert.That(OfflineDaoc.Launcher.BotCharacterGenerator.ClassesOf(2).Select(c => c.Name), Does.Contain("Shaman"));
            Assert.That(OfflineDaoc.Launcher.BotCharacterGenerator.ClassesOf(3).Select(c => c.Name), Does.Contain("Eldritch"));
            Assert.That(OfflineDaoc.Launcher.BotCharacterGenerator.ClassesOf(9), Is.Empty);
        }

        private static StyleRow Style(int id, string spec, int level, int openingType = 0, int openingValue = 0, int result = 0, int stealth = 0,
            string name = "", int endurance = 0, double growth = 0, int toHit = 0, int toDefense = 0) =>
            new(id, spec, level, stealth, openingType, openingValue, result, name, endurance, growth, toHit, toDefense);

        [TestCase(0, 0, 0, "Anytime")]
        [TestCase(0, 0, 7, "After a style")]
        [TestCase(0, 0, 2, "After your Hit")]
        [TestCase(1, 0, 5, "After enemy Evade")]
        [TestCase(1, 0, 3, "After enemy Parry")]
        [TestCase(2, 0, 0, "Back")]
        [TestCase(2, 1, 0, "Side")]
        [TestCase(2, 2, 0, "Front")]
        [TestCase(2, 0, 7, "Back, after a style")]
        public void AStyleIsShownByWhenItCanBeUsed(int openingType, int openingValue, int result, string expected) =>
            Assert.That(StyleEffect(Style(1, "Slash", 1, openingType, openingValue, result)), Is.EqualTo(expected));

        [Test]
        public void AStyleShowsItsStealthButNeitherBonusesNorSpellEffects() =>
            Assert.That(StyleEffect(Style(1, "Slash", 4, 1, 0, 5, 1)), Is.EqualTo("After enemy Evade · from stealth"));

        [Test]
        public void AStyleHintCarriesItsNameAndSkillData() =>
            Assert.That(StyleHint(Style(1, "Crush", 6, name: "Maul", endurance: 15, growth: 0.361, toHit: 15, toDefense: -5)),
                Is.EqualTo("Maul (Crush) · endurance 15 · growth 0.361 · to hit +15 · defense -5"));

        [Test]
        public void BotsWithTheSameSavedSpecsShareABuildRow()
        {
            var entries = BuildEntries([
                "Crush|44;Slash|1;Thrust|1;Shields|1;Chants|48;Two Handed|36;Parry|16",
                "Crush|44;Slash|1;Thrust|1;Shields|1;Chants|48;Two Handed|36;Parry|16",
                "Thrust|39;Shields|42;Chants|50;Parry|6"]);

            Assert.That(entries, Has.Count.EqualTo(2));
            Assert.That(entries[0].Build, Is.EqualTo("Chants 48 · Crush 44 · Two Handed 36 · Parry 16"));
            Assert.That(entries[0].Bots, Is.EqualTo(2));
            Assert.That(entries[1].Build, Is.EqualTo("Chants 50 · Shields 42 · Thrust 39 · Parry 6"));
            Assert.That(entries[1].Bots, Is.EqualTo(1));
        }

        [Test]
        public void TheStylesOfASpecAreItsWeaponLineWithTheirLevels()
        {
            SpecRow[] specs = [new("Slash", "Slash")];
            StyleRow[] styles = [Style(1, "Slash", 4, 2, 0), Style(2, "Slash", 1, 2, 0), Style(3, "Slash", 6), Style(4, "Thrust", 2)];
            var build = Build(2, specs, [], [], _ => null, styles);
            Assert.That(build, Has.Count.EqualTo(1));
            LineEntry line = build[0].Lines.Single();
            Assert.That((line.Name, line.IsBase, line.IsStyles), Is.EqualTo(("Styles", false, true)));
            Assert.That(line.Effects.Select(e => e.Effect), Is.EqualTo(new[] { "Back", "Anytime" }), "the lowest level first");
            Assert.That(line.Effects[0].Levels.Select(l => l.Level), Is.EqualTo(new[] { 1, 4 }));
        }
    }
}
