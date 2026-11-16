namespace DOL.GS
{
    public class RangerBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: three builds, all with the bow. The two builds without it were dropped, the identical copies became one
        /// build each, and Stealth is 35 in every one (it stopped at 33): Celtic Dual pays for it (29, 31 and 19 became 26, 28 and 15).
        /// </summary>
        public RangerBotSpec()
        {
            SpecName = "RangerBotSpec";
            Is2H = false;

            int randBaseWeap = Util.Random(1);

            switch (randBaseWeap)
            {
                case 0: WeaponOneType = eObjectType.Blades; break;
                case 1: WeaponOneType = eObjectType.Piercing; break;
            }

            int randVariance = Util.Random(2);

            SpecType = eSpecType.DualWield;

            switch (randVariance)
            {
                case 0:
                Add(ObjToSpec(WeaponOneType), 32, 0.4f);
                Add(Specs.RecurveBow, 35, 0.9f);
                Add(Specs.Pathfinding, 40, 0.5f);
                Add(Specs.Celtic_Dual, 26, 0.3f);
                Add(Specs.Stealth, 35, 0.2f);
                break;

                case 1:
                Add(ObjToSpec(WeaponOneType), 35, 0.4f);
                Add(Specs.RecurveBow, 35, 0.9f);
                Add(Specs.Pathfinding, 36, 0.5f);
                Add(Specs.Celtic_Dual, 28, 0.3f);
                Add(Specs.Stealth, 35, 0.2f);
                break;

                case 2:
                Add(ObjToSpec(WeaponOneType), 27, 0.4f);
                Add(Specs.RecurveBow, 45, 0.9f);
                Add(Specs.Pathfinding, 40, 0.5f);
                Add(Specs.Celtic_Dual, 15, 0.3f);
                Add(Specs.Stealth, 35, 0.2f);
                break;
            }
        }
    }
}
