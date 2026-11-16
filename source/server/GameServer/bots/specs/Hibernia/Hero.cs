namespace DOL.GS
{
    public class HeroBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: two builds, one hand and shield, or two hands. A bot does not change weapon, so the "hybrid" builds that
        /// trained both weapons and the shield were dropped. The two-hand build trains its weapon and Parry to 50 and puts the rest of
        /// the points (exactly 431) in the one-hand weapon (27) and the shield (10), which it does not use.
        /// </summary>
        public HeroBotSpec(eSpecType spec)
        {
            SpecName = "HeroBotSpec";
            Is2H = false;

            int randBaseWeap = Util.Random(2);

            switch (randBaseWeap)
            {
                case 0: WeaponOneType = eObjectType.Blades; break;
                case 1: WeaponOneType = eObjectType.Piercing; break;
                case 2: WeaponOneType = eObjectType.Blunt; break;
            }

            DamageType = 0;

            if (Util.Random(1) == 0)
                WeaponTwoType = eObjectType.CelticSpear;
            else
                WeaponTwoType = eObjectType.LargeWeapons;

            var randVariance = spec switch
            {
                eSpecType.OneHanded => 0,
                eSpecType.OneHandAndShield => 0,
                eSpecType.TwoHanded => 1,
                eSpecType.TwoHandAndShield => 1,
                eSpecType.TwoHandHybrid => 1,
                _ => Util.Random(1),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.OneHandAndShield;
                Add(ObjToSpec(WeaponOneType), 50, 1.0f);
                Add(Specs.Shields, 50, 0.9f);
                Add(Specs.Parry, 28, 0.1f);
                break;

                case 1:
                Is2H = true;
                SpecType = eSpecType.TwoHandHybrid;
                Add(ObjToSpec(WeaponTwoType), 50, 1.0f);
                Add(Specs.Parry, 50, 0.1f);
                Add(ObjToSpec(WeaponOneType), 27, 0.0f);
                Add(Specs.Shields, 10, 0.0f);
                break;
            }
        }
    }
}
