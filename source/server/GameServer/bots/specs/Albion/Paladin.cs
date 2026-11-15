namespace DOL.GS
{
    public class PaladinBotSpec : BotSpec
    {
        public PaladinBotSpec(eSpecType spec)
        {
            SpecName = "PaladinBotSpec";

            int randBaseWeap = Util.Random(2);

            switch (randBaseWeap)
            {
                case 0:
                WeaponOneType = eObjectType.SlashingWeapon;
                DamageType = eWeaponDamageType.Slash;
                break;

                case 1:
                WeaponOneType = eObjectType.ThrustWeapon;
                DamageType = eWeaponDamageType.Thrust;
                break;

                case 2:
                WeaponOneType = eObjectType.CrushingWeapon;
                DamageType = eWeaponDamageType.Crush;
                break;
            }

            WeaponTwoType = eObjectType.TwoHandedWeapon;

            var randVariance = spec switch
            {
                eSpecType.TwoHanded => Util.Random(0, 1),
                eSpecType.TwoHandHybrid => Util.Random(0, 1),
                eSpecType.OneHanded => Util.Random(2, 7),
                eSpecType.OneHandAndShield => Util.Random(2, 7),
                _ => Util.Random(7),
            };

            // Owner 2026-11-15: a build is a weapon with a shield, or a two-hander with parry, and what is left over goes to Parry
            // (its cap is the rest: the other lines reach their caps first). A two-hander also trains the one-hand line of its damage
            // type: Albion's advanced weapon spec takes its damage variance and weapon skill from that line (AttackComponent.CalculateSpec).
            // About 2,990 spec points at level 50.
            switch (randVariance)
            {
                case 0:
                Is2H = true;
                SpecType = eSpecType.TwoHandHybrid;
                Add(ObjToSpec(WeaponOneType), 44, 0.6f);
                Add(ObjToSpec(WeaponTwoType), 36, 0.8f);
                Add(Specs.Chants, 48, 0.9f);
                Add(Specs.Parry, 16, 0.2f);
                break;

                case 1:
                Is2H = true;
                SpecType = eSpecType.TwoHandHybrid;
                Add(ObjToSpec(WeaponOneType), 40, 0.6f);
                Add(ObjToSpec(WeaponTwoType), 40, 0.8f);
                Add(Specs.Chants, 50, 0.9f);
                Add(Specs.Parry, 11, 0.2f);
                break;

                case 2:
                case 3:
                SpecType = eSpecType.OneHandAndShield;
                Add(ObjToSpec(WeaponOneType), 39, 0.6f);
                Add(Specs.Chants, 50, 1.0f);
                Add(Specs.Shields, 42, 0.7f);
                Add(Specs.Parry, 6, 0.1f);
                break;

                case 4:
                SpecType = eSpecType.OneHandAndShield;
                Add(ObjToSpec(WeaponOneType), 29, 0.6f);
                Add(Specs.Chants, 46, 1.0f);
                Add(Specs.Shields, 50, 0.7f);
                Add(Specs.Parry, 19, 0.1f);
                break;

                case 5:
                SpecType = eSpecType.OneHandAndShield;
                Add(ObjToSpec(WeaponOneType), 29, 0.6f);
                Add(Specs.Chants, 46, 1.0f);
                Add(Specs.Shields, 42, 0.7f);
                Add(Specs.Parry, 33, 0.1f);
                break;

                case 6:
                case 7:
                SpecType = eSpecType.OneHandAndShield;
                Add(ObjToSpec(WeaponOneType), 39, 0.6f);
                Add(Specs.Chants, 48, 1.0f);
                Add(Specs.Shields, 42, 0.7f);
                Add(Specs.Parry, 15, 0.1f);
                break;
            }
        }
    }
}
