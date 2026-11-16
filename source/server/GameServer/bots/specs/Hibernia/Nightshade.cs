namespace DOL.GS
{
    public class NightshadeBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: the identical copies became one build each, and the first build was fixed: its old levels cost 38 points
        /// more than the Nightshade has, so Stealth stopped at 35 with 35 points left over. Now Stealth and Envenom 37 are bought
        /// first and Celtic Dual 12 takes the rest (4 points left, less than the next level).
        /// </summary>
        public NightshadeBotSpec()
        {
            SpecName = "NightshadeBotSpec";
            Is2H = false;

            int randBaseWeap = Util.Random(1);

            switch (randBaseWeap)
            {
                case 0: WeaponOneType = eObjectType.Blades; break;
                case 1: WeaponOneType = eObjectType.Piercing; break;
            }

            int randVariance = Util.Random(4) / 2;

            SpecType = eSpecType.DualWield;

            switch (randVariance)
            {
                case 0:
                Add(ObjToSpec(WeaponOneType), 39, 0.8f);
                Add(Specs.Celtic_Dual, 12, 0.1f);
                Add(Specs.Critical_Strike, 44, 0.9f);
                Add(Specs.Stealth, 37, 0.5f);
                Add(Specs.Envenom, 37, 0.6f);
                break;

                case 1:
                Add(ObjToSpec(WeaponOneType), 39, 0.8f);
                Add(Specs.Celtic_Dual, 23, 0.1f);
                Add(Specs.Critical_Strike, 39, 0.9f);
                Add(Specs.Stealth, 37, 0.5f);
                Add(Specs.Envenom, 37, 0.6f);
                break;

                case 2:
                Add(ObjToSpec(WeaponOneType), 39, 0.9f);
                Add(Specs.Celtic_Dual, 50, 1.0f);
                Add(Specs.Stealth, 34, 0.5f);
                Add(Specs.Envenom, 34, 0.6f);
                break;
            }
        }
    }
}
