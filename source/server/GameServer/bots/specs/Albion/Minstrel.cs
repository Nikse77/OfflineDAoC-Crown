namespace DOL.GS
{
    public class MinstrelBotSpec : BotSpec
    {
        public MinstrelBotSpec()
        {
            SpecName = "MinstrelBotSpec";

            int randBaseWeap = Util.Random(1);

            switch (randBaseWeap)
            {
                case 0: WeaponOneType = eObjectType.SlashingWeapon; break;
                case 1: WeaponOneType = eObjectType.ThrustWeapon; break;
            }

            int randVariance = Util.Random(4);

            SpecType = eSpecType.Instrument;

            // Owner 2026-11-15: the speed song (Instruments 43 and up is the +250 one) and the weapon first, what is left over goes to
            // Stealth (its cap is the rest). About 2,220 spec points at level 50.
            switch (randVariance)
            {
                case 0:
                case 1:
                Add(ObjToSpec(WeaponOneType), 39, 0.6f);
                Add(Specs.Instruments, 50, 1.0f);
                Add(Specs.Stealth, 18, 0.1f);
                break;

                case 2:
                case 3:
                Add(ObjToSpec(WeaponOneType), 42, 0.6f);
                Add(Specs.Instruments, 50, 1.0f);
                Add(Specs.Stealth, 9, 0.1f);
                break;

                case 4:
                Add(ObjToSpec(WeaponOneType), 48, 0.6f);
                Add(Specs.Instruments, 44, 1.0f);
                Add(Specs.Stealth, 10, 0.1f);
                break;
            }
        }
    }
}
