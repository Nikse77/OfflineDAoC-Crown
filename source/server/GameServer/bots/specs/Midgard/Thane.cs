namespace DOL.GS
{
    public class ThaneBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: two builds, one hand and shield or two hands (the build with Stormcalling 48 was dropped, and the two
        /// identical one-hand builds became one).
        /// </summary>
        public ThaneBotSpec(eSpecType spec)
        {
            SpecName = "ThaneBotSpec";

            int randBaseWeap = Util.Random(2);

            switch (randBaseWeap)
            {
                case 0: WeaponOneType = eObjectType.Sword; break;
                case 1: WeaponOneType = eObjectType.Axe; break;
                case 2: WeaponOneType = eObjectType.Hammer; break;
            }

            bool twoHanded = spec switch
            {
                eSpecType.OneHanded => false,
                eSpecType.OneHandAndShield => false,
                eSpecType.OneHandHybrid => false,
                eSpecType.TwoHanded => true,
                _ => Util.Random(3) == 3,
            };

            SpecType = eSpecType.Mid;
            Is2H = twoHanded;

            if (!twoHanded)
            {
                Add(ObjToSpec(WeaponOneType), 39, 0.8f);
                Add(Specs.Stormcalling, 50, 1.0f);
                Add(Specs.Shields, 42, 0.5f);
                Add(Specs.Parry, 6, 0.0f);
            }
            else
            {
                Add(ObjToSpec(WeaponOneType), 50, 0.8f);
                Add(Specs.Stormcalling, 50, 1.0f);
                Add(Specs.Parry, 28, 0.1f);
            }
        }
    }
}
