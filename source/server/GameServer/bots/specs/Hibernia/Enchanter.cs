namespace DOL.GS
{
    public class EnchanterBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: the speed (Maximum Effervescence at 45), the heals and the Underhill creatures are in the Enchantment line,
        /// a base line: the Enchanter has them at its character level, whatever it trains. Enchantments is trained only for the
        /// Enchantment Mastery line (its buffs and procs); the points go to Mana (attacks, slows) and Light (attacks and the charm).
        /// Three builds, a third each: Mana 40, Light 40, and the buff one (Enchantments 44).
        /// </summary>
        public EnchanterBotSpec(eSpecType spec)
        {
            SpecName = "EnchanterBotSpec";

            WeaponOneType = eObjectType.Staff;
            Is2H = true;

            var randVariance = spec switch
            {
                eSpecType.ManaEnchanter => 0,
                eSpecType.LightEnchanter => 1,
                eSpecType.EnchantmentEnchanter => 2,
                _ => Util.Random(2),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.ManaEnchanter;
                Add(Specs.Mana, 40, 1.0f);
                Add(Specs.Enchantments, 29, 0.1f);
                Add(Specs.Light, 21, 0.0f);
                break;

                case 1:
                SpecType = eSpecType.LightEnchanter;
                Add(Specs.Light, 40, 1.0f);
                Add(Specs.Enchantments, 29, 0.1f);
                Add(Specs.Mana, 21, 0.0f);
                break;

                case 2:
                SpecType = eSpecType.EnchantmentEnchanter;
                Add(Specs.Enchantments, 44, 1.0f);
                Add(Specs.Mana, 22, 0.1f);
                Add(Specs.Light, 22, 0.1f);
                break;
            }
        }
    }
}
