namespace DOL.GS
{
    public class ArmsmanBotSpec : BotSpec
    {
        public ArmsmanBotSpec(eSpecType spec)
        {
            SpecName = "ArmsmanBotSpec";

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

            bool rand2H = Util.Random(1) == 0;

            if (rand2H)
                WeaponTwoType = eObjectType.PolearmWeapon;
            else
                WeaponTwoType = eObjectType.TwoHandedWeapon;

            // Owner 2026-11-15: a build is a weapon with a shield, or a two-hander, and what is left over goes to Parry (its cap is
            // the rest: the other lines reach their caps first). The bot fights with the one weapon set its plan names, so no
            // build trains a shield for a two-hander or a two-hander for a shield. Every build trains the crossbow to 15, the level
            // at which the Armsman gets the ability (the defensive pull uses it). A two-hander also trains the one-hand line of
            // its damage type: Albion's advanced weapon spec takes its damage variance and weapon skill from that line
            // (AttackComponent.CalculateSpec). About 2,980 spec points at level 50.
            var randVariance = spec switch
            {
                eSpecType.OneHanded or eSpecType.OneHandAndShield or eSpecType.OneHandHybrid => Util.Random(0, 2),
                eSpecType.TwoHandAndShield or eSpecType.TwoHandHybrid or eSpecType.TwoHanded => Util.Random(3, 5),
                _ => Util.Random(5),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.OneHandAndShield;
                Add(ObjToSpec(WeaponOneType), 50, 1.0f);
                Add(Specs.Shields, 50, 1.0f);
                Add(Specs.Parry, 24, 0.2f);
                Add(Specs.Crossbow, 15, 0.1f);
                break;

                case 1:
                SpecType = eSpecType.OneHandAndShield;
                Add(ObjToSpec(WeaponOneType), 44, 1.0f);
                Add(Specs.Shields, 50, 1.0f);
                Add(Specs.Parry, 34, 0.2f);
                Add(Specs.Crossbow, 15, 0.1f);
                break;

                case 2:
                SpecType = eSpecType.OneHandAndShield;
                Add(ObjToSpec(WeaponOneType), 50, 1.0f);
                Add(Specs.Shields, 42, 0.8f);
                Add(Specs.Parry, 36, 0.2f);
                Add(Specs.Crossbow, 15, 0.1f);
                break;

                case 3:
                Is2H = true;
                SpecType = eSpecType.TwoHandHybrid;
                Add(ObjToSpec(WeaponOneType), 44, 0.6f);
                Add(ObjToSpec(WeaponTwoType), 50, 1.0f);
                Add(Specs.Parry, 34, 0.2f);
                Add(Specs.Crossbow, 15, 0.1f);
                break;

                case 4:
                Is2H = true;
                SpecType = eSpecType.TwoHandHybrid;
                Add(ObjToSpec(WeaponOneType), 50, 0.6f);
                Add(ObjToSpec(WeaponTwoType), 44, 1.0f);
                Add(Specs.Parry, 34, 0.2f);
                Add(Specs.Crossbow, 15, 0.1f);
                break;

                case 5:
                Is2H = true;
                SpecType = eSpecType.TwoHandHybrid;
                Add(ObjToSpec(WeaponOneType), 40, 0.6f);
                Add(ObjToSpec(WeaponTwoType), 50, 1.0f);
                Add(Specs.Parry, 38, 0.2f);
                Add(Specs.Crossbow, 15, 0.1f);
                break;
            }
        }
    }
}
