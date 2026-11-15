namespace DOL.GS
{
    public class ReaverBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-15: Shields 42 in every build (Slam, a nine-second stun style; Mangle at 35 stuns for eight), Soulrending as high as the points
        /// allow, the weapon line next, and what is left over goes to Parry (its cap is the rest). About 2,980 spec points at level 50.
        /// </summary>
        public ReaverBotSpec(eSpecType spec = eSpecType.None)
        {
            SpecName = "ReaverBotSpec";

            if (spec == eSpecType.SoulrendingReaver)
            {
                // Soulrending first with a flail and shield (owner 2026-10-29), on the same points as the others.
                SpecType = eSpecType.OneHandAndShield;
                WeaponOneType = eObjectType.Flexible;
                Add(Specs.Soulrending, 50, 1.0f);
                Add(Specs.Flexible, 39, 0.8f);
                Add(Specs.Shields, 42, 0.5f);
                Add(Specs.Parry, 6, 0.1f);
                return;
            }

            // Flexible six in ten, the other three weapons the rest.
            switch (Util.Random(14))
            {
                case 9: case 10: WeaponOneType = eObjectType.SlashingWeapon; break;
                case 11: case 12: WeaponOneType = eObjectType.ThrustWeapon; break;
                case 13: case 14: WeaponOneType = eObjectType.CrushingWeapon; break;
                default: WeaponOneType = eObjectType.Flexible; break;
            }

            int randVariance = Util.Random(9);

            SpecType = eSpecType.OneHandAndShield;

            switch (randVariance)
            {
                case 0:
                case 1:
                case 2:
                case 3:
                Add(ObjToSpec(WeaponOneType), 39, 0.8f);
                Add(Specs.Soulrending, 50, 1.0f);
                Add(Specs.Shields, 42, 0.5f);
                Add(Specs.Parry, 6, 0.1f);
                break;

                case 4:
                case 5:
                case 6:
                Add(ObjToSpec(WeaponOneType), 45, 0.8f);
                Add(Specs.Soulrending, 45, 1.0f);
                Add(Specs.Shields, 42, 0.5f);
                Add(Specs.Parry, 4, 0.1f);
                break;

                default:
                Add(ObjToSpec(WeaponOneType), 46, 0.8f);
                Add(Specs.Soulrending, 44, 1.0f);
                Add(Specs.Shields, 42, 0.5f);
                Add(Specs.Parry, 3, 0.1f);
                break;
            }
        }
    }
}
