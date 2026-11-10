using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_RealmEnchanter
    {
        [Test]
        public void Effects_HaveUniqueNamesAndSpells()
        {
            foreach (RealmEnchanter.Effect[] list in new[] { RealmEnchanter.WeaponEffects, RealmEnchanter.ArmorEffects })
            {
                Assert.That(list.Select(e => e.Name).Distinct().Count(), Is.EqualTo(list.Length));
                Assert.That(list.Select(e => e.SpellId).Distinct().Count(), Is.EqualTo(list.Length));
            }
            Assert.That(RealmEnchanter.WeaponEffects.Select(e => e.SpellId).Intersect(RealmEnchanter.ArmorEffects.Select(e => e.SpellId)), Is.Empty);
        }

        [Test]
        public void KindOf_SeparatesWeaponsArmorAndTheRest()
        {
            Assert.That(RealmEnchanter.KindOf((int)eObjectType.SlashingWeapon), Is.EqualTo(RealmEnchanter.Kind.Weapon));
            Assert.That(RealmEnchanter.KindOf((int)eObjectType.Plate), Is.EqualTo(RealmEnchanter.Kind.Armor));
            Assert.That(RealmEnchanter.KindOf((int)eObjectType.Shield), Is.EqualTo(RealmEnchanter.Kind.Armor));
            Assert.That(RealmEnchanter.KindOf((int)eObjectType.Instrument), Is.EqualTo(RealmEnchanter.Kind.None));
            Assert.That(RealmEnchanter.KindOf((int)eObjectType.Magical), Is.EqualTo(RealmEnchanter.Kind.None));
        }

        [Test]
        public void PlaceFor_FillsFirstFreeThenReplacesFirst()
        {
            Assert.That(RealmEnchanter.PlaceFor(0, 0), Is.EqualTo(0));
            Assert.That(RealmEnchanter.PlaceFor(5, 0), Is.EqualTo(1));
            Assert.That(RealmEnchanter.PlaceFor(5, 6), Is.EqualTo(0));
        }
    }
}
