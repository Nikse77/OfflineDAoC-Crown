namespace DOL.GS
{
    public class ScoutBotSpec : BotSpec
    {
        public ScoutBotSpec()
        {
            SpecName = "ScoutBotSpec";
            Is2H = false;

            int randBaseWeap = Util.Random(1);

            switch (randBaseWeap)
            {
                case 0: WeaponOneType = eObjectType.SlashingWeapon; break;
                case 1: WeaponOneType = eObjectType.ThrustWeapon; break;
            }

            // Owner 2026-11-15: every Scout is an archer first (Longbow 50: Critical Shot, Penetrating Arrow 3, Rapid Fire 2) with the
            // shield stun style Slam (Shields 42) and Stealth 35; the rest goes to the one-hand weapon. About 2,980 spec points at level 50.
            SpecType = eSpecType.OneHandAndShield;
            Add(ObjToSpec(WeaponOneType), 18, 0.7f);
            Add(Specs.Longbow, 50, 0.8f);
            Add(Specs.Shields, 42, 0.6f);
            Add(Specs.Stealth, 35, 0.1f);
        }
    }
}
