using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DOL.Database;
using DOL.GS;
using DOL.GS.PlayerClass;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_PlayerCharmSelectionMenu
    {
        private sealed class TestRegion : Region
        {
            private TestRegion() : base(default) { }
            public bool Capital = false;
            public override bool IsCapitalCity => Capital;
        }
        private sealed class Player : GamePlayer
        {
            private Player() : base(null, null) { }
            public byte TestLevel;
            public ushort RegionId;
            public override ICharacterClass CharacterClass => new ClassSorcerer();
            public override byte Level => TestLevel;
            public override bool IsAlive => true;
            public override ushort CurrentRegionID { get => RegionId; set => RegionId = value; }
        }

        [Test]
        public void AllEligibleNamesAreShownInsteadOfRandomShortlist()
        {
            DbMob[] input = Enumerable.Range(0, 24).Select(i => new DbMob { Name = "mob " + i, Level = 30 }).ToArray();
            DbMob[] pool = PlayerGeneratedCharmPolicy.SelectTemplates(input.Concat(input), 30);
            Assert.That(pool, Has.Length.EqualTo(24));
            Assert.That(PlayerCharmSelectionMenu.Pages(pool), Has.Count.EqualTo(1), "24 short names fit on one page");
            string only = PlayerCharmSelectionMenu.BuildPage(pool, 0, 30);
            foreach (int index in Enumerable.Range(0, 24))
                Assert.That(only, Does.Contain("[" + PlayerCharmSelectionMenu.ChoiceLabel(index, pool[index]) + "]"));
            Assert.That(only, Does.Not.Contain("[Next]").And.Not.Contain("[Previous]"));
            Assert.That(only, Does.Contain("level 30"));
            Assert.That(PlayerCharmSelectionMenu.LifetimeMilliseconds, Is.EqualTo(600_000));
        }

        private static DbMob[] Creatures(int count, string prefix = "a creature with a fairly long name ") =>
            Enumerable.Range(0, count).Select(i => new DbMob { Name = prefix + i, Level = 30 }).ToArray();

        [Test]
        public void ThePagesHoldEveryCreatureInOrderAndTheLinksWorkOnTheirOwnPage()
        {
            DbMob[] pool = Creatures(120);

            var pages = PlayerCharmSelectionMenu.Pages(pool);

            Assert.That(pages.Count, Is.GreaterThan(1));
            Assert.That(pages[0].Start, Is.EqualTo(0));
            for (int p = 1; p < pages.Count; p++)
                Assert.That(pages[p].Start, Is.EqualTo(pages[p - 1].Start + pages[p - 1].Count), "no gap, no overlap");
            Assert.That(pages.Sum(page => page.Count), Is.EqualTo(120));
            for (int p = 0; p < pages.Count; p++)
            {
                string text = PlayerCharmSelectionMenu.BuildPage(pool, p, 30);
                foreach (int index in Enumerable.Range(pages[p].Start, pages[p].Count))
                    Assert.That(text, Does.Contain("[" + PlayerCharmSelectionMenu.ChoiceLabel(index, pool[index]) + "]"));
            }
        }

        [Test]
        public void AFullPageWithItsHeaderAndButtonsStaysUnderOnePacket()
        {
            DbMob[] pool = Creatures(200, new string('x', 60));

            for (int p = 0; p < PlayerCharmSelectionMenu.Pages(pool).Count; p++)
                Assert.That(PlayerCharmSelectionMenu.BuildPage(pool, p, 50).Length, Is.LessThan(2_048));
        }

        [Test]
        public void NoCreatureGivesOneEmptyPageAndAHugeNameStillGetsItsOwn()
        {
            var none = PlayerCharmSelectionMenu.Pages(Creatures(0));
            Assert.That(none, Has.Count.EqualTo(1));
            Assert.That(none[0].Count, Is.EqualTo(0));

            var huge = PlayerCharmSelectionMenu.Pages(new[] { new DbMob { Name = new string('y', 3_000), Level = 30 } });
            Assert.That(huge, Has.Count.EqualTo(1));
            Assert.That(huge[0].Count, Is.EqualTo(1));
        }

        [Test]
        public void TheCastersComeFirstThenTheOthersEachGroupByName()
        {
            var roles = new System.Collections.Generic.Dictionary<string, CharmCreatureRole>
            {
                ["zeta mage"] = CharmCreatureRole.Caster,
                ["alpha warrior"] = CharmCreatureRole.Melee,
                ["beta archer"] = CharmCreatureRole.Archer,
                ["Delta shaman"] = CharmCreatureRole.Caster | CharmCreatureRole.Melee,
                ["gamma brute"] = CharmCreatureRole.Melee,
                ["Alpha seer"] = CharmCreatureRole.Caster,
            };
            DbMob[] mobs = roles.Keys.Select(name => new DbMob { Name = name, Level = 30 }).ToArray();

            DbMob[] ordered = PlayerCharmSelectionMenu.Ordered(mobs, mob => roles[mob.Name]);

            Assert.That(ordered.Select(mob => mob.Name), Is.EqualTo(new[]
                { "Alpha seer", "Delta shaman", "zeta mage", "alpha warrior", "beta archer", "gamma brute" }));
        }

        [Test]
        public void NamesCannotInjectMenuLinks()
        {
            var choices = new[] { new DbMob { Name = "strange [Next]\nname", Level = 30 } };
            string page = PlayerCharmSelectionMenu.BuildPage(choices, 0, 30);
            Assert.That(Regex.Matches(page, @"\[([^\]]+)\]"), Has.Count.EqualTo(2));
            Assert.That(page, Does.Contain("[1: strange (Next) name (Melee)]"));
        }

        [TestCase(954, 30, 1, false, true)]
        [TestCase(955, 30, 1, false, false)]
        [TestCase(954, 29, 1, false, false)]
        [TestCase(954, 30, 2, false, false)]
        [TestCase(954, 30, 1, true, false)]
        public void SelectionIsSingleUseAndBoundToSpellLevelAndRegion(int spellId, int savedLevel,
            int savedRegion, bool expired, bool expected)
        {
            Player player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
            player.TestLevel = 30;
            player.RegionId = 1;
            player.ObjectState = GameObject.eObjectState.Active;
            player.CurrentRegion = (TestRegion)RuntimeHelpers.GetUninitializedObject(typeof(TestRegion));
            typeof(GameLiving).GetField("<TempProperties>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(player, new PropertyCollection());
            DbMob mob = new() { Name = "chosen creature", Level = 30 };
            Type choiceType = typeof(PlayerCharmSelectionMenu).GetNestedType("Choice", BindingFlags.NonPublic);
            object choice = Activator.CreateInstance(choiceType, spellId, savedLevel, (ushort)savedRegion,
                GameLoop.GameLoopTime + (expired ? -1L : 30_000L), mob);
            player.TempProperties.SetProperty("OfflineDAoC.PlayerCharmChoice", choice);
            var spell = new Spell(new DbSpell { SpellID = 954, Type = "Charm", Target = "Enemy" }, 20);
            Assert.That(PlayerCharmSelectionMenu.TakeChoice(player, spell), expected ? Is.SameAs(mob) : Is.Null);
            Assert.That(PlayerCharmSelectionMenu.TakeChoice(player, spell), Is.Null);
        }

        [Test]
        public void PlayerOnlyApiCannotAcceptGameBotsAndRankExamplesStayUnchanged()
        {
            Assert.That(typeof(GamePlayer).IsAssignableFrom(typeof(GameBot)), Is.False);
            Assert.That(PlayerGeneratedCharmPolicy.TargetLevel(eCharacterClass.Sorcerer, 954, 30), Is.EqualTo(30));
            Assert.That(PlayerGeneratedCharmPolicy.TargetLevel(eCharacterClass.Sorcerer, 955, 32), Is.EqualTo(33));
        }
    }
}
