using System.Collections.Generic;
using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-19: the lists behind the Master of Forms and the Master of Gear.</summary>
    [TestFixture]
    public class UT_ModelShowcaseCatalog
    {
        private static ModelShowcaseCatalog.Entry E(int model, string name, string group, int used = 0) => new(model, name, group, 0, "", used);

        [Test]
        public void BodyLinesSkipTheHeaderAndShortLinesAndKeepTheFemaleFlag()
        {
            var bodies = ModelShowcaseCatalog.ParseBodies(new[]
            {
                "id;name;nif;fem", "365;Celt female shop 1;251;1", "362;Celt male shop 3;250;0", "oops", "x;Bad;1;0", "0;Zero;1;0",
            });

            Assert.That(bodies.Select(body => (body.Model, body.Name, body.Nif, body.Female)),
                Is.EqualTo(new[] { (365, "Celt female shop 1", "251", true), (362, "Celt male shop 3", "250", false) }));
        }

        [Test]
        public void ANameWithBracketsCannotBecomeAChatLink()
        {
            var body = ModelShowcaseCatalog.ParseBodies(new[] { "7;Guard [Albion];1;0" }).Single();

            Assert.That(body.Name, Is.EqualTo("Guard (Albion)"));
        }

        [TestCase("Briton Male Merchant 2", "briton")]
        [TestCase("  High Male Merchant 3", "high")]
        [TestCase("Demon", "demon")]
        [TestCase("", "")]
        public void ABodyBelongsToTheRaceOfTheFirstWordOfItsName(string name, string group)
        {
            Assert.That(ModelShowcaseCatalog.GroupOfBody(name), Is.EqualTo(group));
        }

        [Test]
        public void BodiesCarryHowManyMobsAndTemplatesUseThem()
        {
            var bodies = Enumerable.Range(1, ModelShowcaseCatalog.SmallestBodyGroup)
                .Select(i => new ModelShowcaseCatalog.Body(i + 10, "Briton Male Merchant " + (11 - i), "5", false)).ToList();
            var entries = ModelShowcaseCatalog.BodyEntries(bodies, new Dictionary<int, int> { [19] = 77 });

            Assert.That(entries.First().Used, Is.EqualTo(0), "ordered by name, unused ones show 0");
            Assert.That(entries.Single(entry => entry.Model == 19).Used, Is.EqualTo(77));
            Assert.That(entries.All(entry => entry.Group == "briton"));
        }

        [Test]
        public void RacesWithFewBodiesShareTheOtherGroup()
        {
            var bodies = Enumerable.Range(1, ModelShowcaseCatalog.SmallestBodyGroup)
                .Select(i => new ModelShowcaseCatalog.Body(i, "Briton Guard " + i, "5", false))
                .Append(new ModelShowcaseCatalog.Body(50, "Zombie Walker", "6", false))
                .Append(new ModelShowcaseCatalog.Body(51, "Vendo Man", "7", false));

            var groups = ModelShowcaseCatalog.Groups(ModelShowcaseCatalog.BodyEntries(bodies, new Dictionary<int, int>()));

            Assert.That(groups.Select(group => (group.Group, group.Count)),
                Is.EqualTo(new[] { ("briton", ModelShowcaseCatalog.SmallestBodyGroup), (ModelShowcaseCatalog.OtherBodies, 2) }));
        }

        [Test]
        public void TheGroupListOfTheRealBodiesFitsOnePopup()
        {
            var entries = ModelShowcaseCatalog.BodyEntries(
                ModelShowcaseCatalog.ParseBodies(ModelShowcaseCatalog.ReadResource(ModelShowcaseCatalog.BodiesResource)), new Dictionary<int, int>());
            var groups = ModelShowcaseCatalog.Groups(entries);

            // The popup also carries a header and a footer, so the lines of the groups get the same budget as a page.
            int length = groups.Sum(group => $"[{group.Group}] {group.Count} ({group.Unused} not used)\n".Length);
            Assert.That(length, Is.LessThan(ModelShowcaseCatalog.PageCharacters),
                "an oversized popup is discarded by the server (it was 74 groups, 2,188 bytes)");
        }

        [Test]
        public void AModelAnItemUsesTakesItsSlotFromTheItemTableAndAnyOtherKeepsTheGuess()
        {
            var gear = new[]
            {
                new ModelShowcaseCatalog.Gear(10, "Used Sword", "sword01", 10, "weapon"),
                new ModelShowcaseCatalog.Gear(11, "Free Axe", "axe01", 10, "weapon"),
                new ModelShowcaseCatalog.Gear(12, "Used Mace", "mace01", 10, "weapon"),
            };
            var usage = new Dictionary<int, ModelShowcaseCatalog.GearUsage>
            {
                [10] = new(5, 12, 6),    // really a two-handed weapon
                [12] = new(2, 25, 35),   // really a chest piece
            };

            var entries = ModelShowcaseCatalog.GearEntries(gear, usage).ToDictionary(entry => entry.Model);

            Assert.That((entries[10].Slot, entries[10].Group, entries[10].Used), Is.EqualTo((12, "weapons", 5)));
            Assert.That((entries[12].Slot, entries[12].Group, entries[12].Used), Is.EqualTo((25, "torsos", 2)));
            Assert.That((entries[11].Slot, entries[11].Group, entries[11].Used), Is.EqualTo((10, "weapons", 0)));
            Assert.That(entries[11].Detail, Does.Contain("slot guessed"));
            Assert.That(entries[10].Detail, Does.Not.Contain("guessed"));
        }

        [Test]
        public void AShieldIsAShieldWhenTheItemTableSaysSoOrWhenNoItemUsesItAndTheCatalogSaysSo()
        {
            var gear = new[]
            {
                new ModelShowcaseCatalog.Gear(1, "Round Shield", "sh_round", 11, "shield"),
                new ModelShowcaseCatalog.Gear(2, "Old Shield", "sh_old", 11, "shield"),
                new ModelShowcaseCatalog.Gear(3, "Odd Buckler", "b_odd", 10, "weapon"),
            };
            var usage = new Dictionary<int, ModelShowcaseCatalog.GearUsage>
            {
                [2] = new(4, 10, 3),     // an item table that uses it as a weapon beats the catalog
                [3] = new(1, 11, 42),    // an item table that uses it as a shield beats the catalog
            };

            var entries = ModelShowcaseCatalog.GearEntries(gear, usage).ToDictionary(entry => entry.Model);

            Assert.That(entries[1].Group, Is.EqualTo("shields"));
            Assert.That(entries[2].Group, Is.EqualTo("weapons"));
            Assert.That(entries[3].Group, Is.EqualTo("shields"));
            Assert.That(entries[3].Slot, Is.EqualTo(ModelShowcaseCatalog.ShieldSlot));
        }

        [TestCase(10, "weapons")]
        [TestCase(11, "weapons")]
        [TestCase(12, "weapons")]
        [TestCase(13, "bows")]
        [TestCase(21, "helms")]
        [TestCase(22, "gloves")]
        [TestCase(23, "boots")]
        [TestCase(25, "torsos")]
        [TestCase(26, "cloaks")]
        [TestCase(27, "legs")]
        [TestCase(28, "arms")]
        [TestCase(24, "other")]
        public void EverySlotHasAGroup(int slot, string group)
        {
            Assert.That(ModelShowcaseCatalog.GroupOfGear(false, slot), Is.EqualTo(group));
            Assert.That(ModelShowcaseCatalog.GroupOfGear(true, slot), Is.EqualTo("shields"));
        }

        [Test]
        public void TheGroupsCountTheirModelsAndTheOnesNothingUses()
        {
            var entries = new[] { E(1, "a", "x", 3), E(2, "b", "x"), E(3, "c", "y"), E(4, "d", "x") };

            Assert.That(ModelShowcaseCatalog.Groups(entries), Is.EqualTo(new[] { ("x", 3, 2), ("y", 1, 1) }));
        }

        [Test]
        public void TheFiltersNarrowTheListByGroupByUsageAndByNameAtOnce()
        {
            var entries = new[]
            {
                E(1, "Short Sword", "weapons", 2), E(2, "Long Sword", "weapons"), E(3, "Long Axe", "weapons"), E(4, "Long Sword", "shields"),
            };

            Assert.That(ModelShowcaseCatalog.Filter(entries, null, false, null).Count, Is.EqualTo(4));
            Assert.That(ModelShowcaseCatalog.Filter(entries, "weapons", false, null).Select(entry => entry.Model), Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(ModelShowcaseCatalog.Filter(entries, "weapons", true, null).Select(entry => entry.Model), Is.EqualTo(new[] { 2, 3 }));
            Assert.That(ModelShowcaseCatalog.Filter(entries, "weapons", true, "  SWORD ").Select(entry => entry.Model), Is.EqualTo(new[] { 2 }),
                "the search ignores case and the spaces around it");
            Assert.That(ModelShowcaseCatalog.Filter(entries, null, false, "long").Select(entry => entry.Model), Is.EqualTo(new[] { 2, 3, 4 }));
        }

        [Test]
        public void ALineTellsTheNumberTheNameAndWhetherAnythingUsesTheModel()
        {
            Assert.That(ModelShowcaseCatalog.LineOf(3, E(1, "Round Shield", "s")), Is.EqualTo("[show 3] Round Shield - not used\n"));
            Assert.That(ModelShowcaseCatalog.LineOf(4, E(1, "Round Shield", "s", 12)), Is.EqualTo("[show 4] Round Shield - used 12\n"));
        }

        [Test]
        public void PagesKeepEveryEntryAndItsNumberAndStayUnderTheLimit()
        {
            var entries = Enumerable.Range(1, 200).Select(i => E(i, "Model number " + i, "g", i % 3)).ToList();

            var pages = ModelShowcaseCatalog.Pages(entries);

            Assert.That(pages.SelectMany(page => page).Select(item => item.Number), Is.EqualTo(Enumerable.Range(1, 200)));
            Assert.That(pages.Count, Is.GreaterThan(1));
            foreach (var page in pages)
                Assert.That(page.Sum(item => ModelShowcaseCatalog.LineOf(item.Number, item.Entry).Length), Is.LessThanOrEqualTo(ModelShowcaseCatalog.PageCharacters));
        }

        [Test]
        public void AnEmptyListHasOneEmptyPageAndALongLineStillGetsAPage()
        {
            Assert.That(ModelShowcaseCatalog.Pages(new List<ModelShowcaseCatalog.Entry>()).Count, Is.EqualTo(1));
            Assert.That(ModelShowcaseCatalog.Pages(new[] { E(1, new string('x', 80), "g") }, characters: 10).Single().Count, Is.EqualTo(1));
        }

        [Test]
        public void TheFilesEmbeddedInTheServerHoldBodiesAndGearOfEveryKind()
        {
            var bodies = ModelShowcaseCatalog.ParseBodies(ModelShowcaseCatalog.ReadResource(ModelShowcaseCatalog.BodiesResource));
            var gear = ModelShowcaseCatalog.ParseGear(ModelShowcaseCatalog.ReadResource(ModelShowcaseCatalog.GearResource));

            Assert.That(bodies.Count, Is.GreaterThan(500));
            Assert.That(bodies.Select(body => body.Model).Distinct().Count(), Is.EqualTo(bodies.Count), "one row per model id");
            Assert.That(gear.Count, Is.GreaterThan(2000));
            Assert.That(gear.Select(piece => piece.Model).Distinct().Count(), Is.EqualTo(gear.Count), "one row per model id");
            Assert.That(gear.Select(piece => piece.Kind).Distinct(), Is.EquivalentTo(new[] { "weapon", "shield", "armor" }));
            Assert.That(gear.All(piece => ModelShowcaseCatalog.GroupOfGear(piece.Kind == "shield", piece.Slot) != "other"), "every guess lands in a group");
        }

        [Test]
        public void ADataFileThatIsMissingGivesAnEmptyList()
        {
            Assert.That(ModelShowcaseCatalog.ReadResource("no_such_file.csv"), Is.Empty);
        }
    }
}
