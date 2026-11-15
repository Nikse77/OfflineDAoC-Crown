namespace DOL.GS
{
    public class MercenaryBotSpec : BotSpec
    {
        public MercenaryBotSpec(eSpecType spec)
        {
            SpecName = "MercenaryBotSpec";

            int randBaseWeap = Util.Random(2);

            switch (randBaseWeap)
            {
                case 0: WeaponOneType = eObjectType.SlashingWeapon; break;
                case 1: WeaponOneType = eObjectType.ThrustWeapon; break;
                case 2: WeaponOneType = eObjectType.CrushingWeapon; break;
            }

            // Owner 2026-11-15: a build is two weapons or a weapon with a shield (the left hand holds one or the other, so no build trains
            // both Dual Wield and Shields), and what is left over goes to Parry (its cap is the rest: the other lines reach their caps
            // first). Nine in ten dual wield. About 2,980 spec points at level 50.
            var randVariance = spec switch
            {
                eSpecType.DualWield => Util.Random(0, 26),
                eSpecType.OneHandAndShield => Util.Random(27, 29),
                _ => Util.Random(29),
            };

            switch (randVariance)
            {
                case 27:
                SpecType = eSpecType.OneHandAndShield;
                Add(ObjToSpec(WeaponOneType), 50, 1.0f);
                Add(Specs.Shields, 50, 1.0f);
                Add(Specs.Parry, 28, 0.2f);
                break;

                case 28:
                SpecType = eSpecType.OneHandAndShield;
                Add(ObjToSpec(WeaponOneType), 44, 1.0f);
                Add(Specs.Shields, 50, 1.0f);
                Add(Specs.Parry, 37, 0.2f);
                break;

                case 29:
                SpecType = eSpecType.OneHandAndShield;
                Add(ObjToSpec(WeaponOneType), 50, 1.0f);
                Add(Specs.Shields, 42, 0.8f);
                Add(Specs.Parry, 39, 0.2f);
                break;

                default:
                SpecType = eSpecType.DualWield;
                Add(ObjToSpec(WeaponOneType), 50, 0.8f);
                Add(Specs.Dual_Wield, 50, 1.0f);
                Add(Specs.Parry, 28, 0.2f);
                break;
            }
        }
    }
}
