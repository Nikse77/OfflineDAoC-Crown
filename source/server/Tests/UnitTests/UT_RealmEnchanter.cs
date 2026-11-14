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
        public void ChargedEffects_AreTheTenTheOwnerChoseWithFiftyCharges()
        {
            Assert.That(RealmEnchanter.ChargesPerPurchase, Is.EqualTo(50));
            Assert.That(RealmEnchanter.ChargedEffects.Select(e => e.Name), Is.EqualTo(new[]
            {
                "magic shield", "acuity 75", "dex/qui 63", "str/con 75", "combat speed", "power regen", "endurance regen",
                "heal 254", "power restore", "endurance restore",
            }));
            Assert.That(RealmEnchanter.ChargedEffects.Select(e => e.SpellId), Is.EqualTo(new[]
                { 995001, 995002, 995003, 995004, 995005, 995006, 995007, 33033, 33034, 33100 }));
        }

        // The copies of the acuity and dex/qui charges stand where the originals stood: two buff charges at a time, ended when the item is taken off.
        [Test]
        public void TheCopiesOfTheBuffChargesStillCountAsBuffCharges()
        {
            foreach (int original in new[] { 31130, 31132 })
                Assert.That(GamePlayer.SelfBuffChargeIDs, Does.Contain(original));
            RealmEnchanter.Effect acuity = RealmEnchanter.ChargedEffects.First(e => e.Name == "acuity 75");
            RealmEnchanter.Effect dexQui = RealmEnchanter.ChargedEffects.First(e => e.Name == "dex/qui 63");
            Assert.That(GamePlayer.SelfBuffChargeIDs, Does.Contain(acuity.SpellId));
            Assert.That(GamePlayer.SelfBuffChargeIDs, Does.Contain(dexQui.SpellId));
        }

        [Test]
        public void ChargedEffects_NeverShareANameWithAProcOfWeaponsOrArmour()
        {
            var charged = RealmEnchanter.ChargedEffects.Select(e => e.Name).ToArray();
            Assert.That(charged.Distinct().Count(), Is.EqualTo(charged.Length));
            foreach (RealmEnchanter.Effect[] procs in new[] { RealmEnchanter.WeaponEffects, RealmEnchanter.ArmorEffects })
                Assert.That(procs.Select(e => e.Name).Intersect(charged), Is.Empty);
        }

        [Test]
        public void PlacesFor_FillsTheFirstFreeChargePlaceElseReplacesTheFirstAndClears()
        {
            RealmEnchanter.Effect speed = RealmEnchanter.ChargedEffects.First(e => e.Name == "combat speed");
            RealmEnchanter.Effect heal = RealmEnchanter.ChargedEffects.First(e => e.Name == "heal 254");
            RealmEnchanter.Effect acuity = RealmEnchanter.ChargedEffects.First(e => e.Name == "acuity 75");

            var empty = RealmEnchanter.PlacesFor(0, 0, 0, 0, 0, 0, speed);
            Assert.That(empty, Is.EqualTo(new RealmEnchanter.ChargePlaces(995005, 50, 50, 0, 0, 0)), "the first place, fifty charges");

            var one = RealmEnchanter.PlacesFor(995005, 50, 12, 0, 0, 0, heal);
            Assert.That(one, Is.EqualTo(new RealmEnchanter.ChargePlaces(995005, 50, 12, 33033, 50, 50)), "the second place; the first keeps its charges");

            var both = RealmEnchanter.PlacesFor(995005, 50, 12, 33033, 50, 7, acuity);
            Assert.That(both, Is.EqualTo(new RealmEnchanter.ChargePlaces(995002, 50, 50, 33033, 50, 7)), "both taken: the first is replaced");

            Assert.That(RealmEnchanter.PlacesFor(995005, 50, 12, 33033, 50, 7, null), Is.EqualTo(new RealmEnchanter.ChargePlaces(0, 0, 0, 0, 0, 0)), "clears both");
        }

        [Test]
        public void ProcChanceFor_LandsOnSeventeenPercentWhateverTheWeaponSpeed()
        {
            Assert.That(RealmEnchanter.ProcPercent, Is.EqualTo(17));
            Assert.That(RealmEnchanter.ProcChanceFor(RealmEnchanter.Kind.Armor, 0), Is.EqualTo(17), "armour and shields: the byte is the percent");
            Assert.That(RealmEnchanter.ProcChanceFor(RealmEnchanter.Kind.Weapon, 35), Is.EqualTo(17), "a 3.5 weapon: the byte is the percent");
            for (int speed = 20; speed <= 70; speed += 5)
            {
                // GameLiving.CheckWeaponMagicalEffect: byte * (speed / 3.5) percent.
                double effective = RealmEnchanter.ProcChanceFor(RealmEnchanter.Kind.Weapon, speed) * (speed / 35.0);
                Assert.That(effective, Is.EqualTo(17).Within(1.0), $"speed {speed / 10.0}");
            }
        }

        [Test]
        public void Menus_StayUnderTheServersPacketLimit()
        {
            // The server drops a packet over 2,048 bytes (PacketProcessor.ValidatePacketSize); the header takes about 15.
            string longName = new('x', 80);
            Assert.Multiple(() =>
            {
                foreach (RealmEnchanter.Kind kind in new[] { RealmEnchanter.Kind.Weapon, RealmEnchanter.Kind.Armor })
                    Assert.That(System.Text.Encoding.UTF8.GetByteCount(RealmEnchanter.EffectsMenu(longName, kind)), Is.LessThan(2000), $"{kind} menu");
                Assert.That(System.Text.Encoding.UTF8.GetByteCount(RealmEnchanter.ChargedMenu(longName)), Is.LessThan(2000), "charged menu");
            });
        }

        [Test]
        public void Menus_ListEveryEffectAndPointToTheChargedOnes()
        {
            string weapon = RealmEnchanter.EffectsMenu("Sword", RealmEnchanter.Kind.Weapon);
            foreach (RealmEnchanter.Effect effect in RealmEnchanter.WeaponEffects)
                Assert.That(weapon, Does.Contain($"[{effect.Name}]"));
            Assert.That(weapon, Does.Contain("[charges]"));
            string charged = RealmEnchanter.ChargedMenu("Sword");
            foreach (RealmEnchanter.Effect effect in RealmEnchanter.ChargedEffects)
                Assert.That(charged, Does.Contain($"[{effect.Name}]"));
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
