namespace DOL.GS
{
    public class InfiltratorBotSpec : BotSpec
    {
        public InfiltratorBotSpec()
        {
            SpecName = "InfiltratorBotSpec";
            Is2H = false;

            int randBaseWeap = Util.Random(1);

            switch (randBaseWeap)
            {
                case 0: WeaponOneType = eObjectType.SlashingWeapon; break;
                case 1: WeaponOneType = eObjectType.ThrustWeapon; break;
            }

            // Owner 2026-11-15: Stealth and Envenom at 35 (33 where the points run out), the rest between the weapon, Critical Strike
            // and Dual Wield; what is left goes to Dual Wield. About 3,700 spec points at level 50.
            int randVariance = Util.Random(9);

            SpecType = eSpecType.DualWield;

            switch (randVariance)
            {
                case 0:
                case 1:
                case 2:
                case 3:
                Add(ObjToSpec(WeaponOneType), 44, 0.8f);
                Add(Specs.Dual_Wield, 18, 0.2f);
                Add(Specs.Critical_Strike, 50, 0.9f);
                Add(Specs.Stealth, 35, 0.5f);
                Add(Specs.Envenom, 35, 0.6f);
                break;

                case 4:
                case 5:
                case 6:
                Add(ObjToSpec(WeaponOneType), 50, 0.8f);
                Add(Specs.Dual_Wield, 18, 0.2f);
                Add(Specs.Critical_Strike, 44, 0.9f);
                Add(Specs.Stealth, 35, 0.5f);
                Add(Specs.Envenom, 35, 0.6f);
                break;

                default:
                Add(ObjToSpec(WeaponOneType), 39, 0.8f);
                Add(Specs.Dual_Wield, 38, 0.9f);
                Add(Specs.Critical_Strike, 44, 0.3f);
                Add(Specs.Stealth, 33, 0.5f);
                Add(Specs.Envenom, 35, 0.6f);
                break;
            }
        }
    }
}
