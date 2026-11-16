namespace DOL.GS
{
    public class ChampionBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: two builds, one hand and shield, or two hands. The one-hand build with Shields 28 was dropped and the two
        /// identical two-hand copies became one.
        /// </summary>
        public ChampionBotSpec(eSpecType spec)
        {
            SpecName = "ChampionBotSpec";

            int randBaseWeap = Util.Random(2);

            switch (randBaseWeap)
            {
                case 0: WeaponOneType = eObjectType.Blades; break;
                case 1: WeaponOneType = eObjectType.Piercing; break;
                case 2: WeaponOneType = eObjectType.Blunt; break;
            }

            WeaponTwoType = eObjectType.LargeWeapons;

            var randVariance = spec switch
            {
                eSpecType.OneHanded => 0,
                eSpecType.OneHandAndShield => 0,
                eSpecType.TwoHanded => 1,
                _ => Util.Random(1),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.OneHandAndShield;
                Add(ObjToSpec(WeaponOneType), 39, 0.8f);
                Add(Specs.Valor, 50, 1.0f);
                Add(Specs.Shields, 42, 0.5f);
                Add(Specs.Parry, 6, 0.1f);
                break;

                case 1:
                Is2H = true;
                SpecType = eSpecType.TwoHanded;
                Add(ObjToSpec(WeaponTwoType), 50, 0.9f);
                Add(Specs.Valor, 50, 1.0f);
                Add(Specs.Parry, 28, 0.1f);
                break;
            }
        }
    }
}
