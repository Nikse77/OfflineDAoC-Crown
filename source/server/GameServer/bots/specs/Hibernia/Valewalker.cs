namespace DOL.GS
{
    public class ValewalkerBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: four builds. The build with Arboreal Path 34 was dropped (it loses the strongest Lifedrain and pets) and
        /// the two identical copies of the Arboreal Path 43 / Scythe 50 build became one.
        /// </summary>
        public ValewalkerBotSpec()
        {
            SpecName = "ValewalkerBotSpec";

            WeaponOneType = eObjectType.Scythe;
            Is2H = true;

            int randVariance = Util.Random(3);

            SpecType = eSpecType.TwoHanded;

            switch (randVariance)
            {
                case 0:
                Add(Specs.Arboreal_Path, 43, 0.8f);
                Add(Specs.Parry, 23, 0.3f);
                Add(ObjToSpec(WeaponOneType), 44, 0.9f);
                break;

                case 1:
                Add(Specs.Arboreal_Path, 43, 0.8f);
                Add(Specs.Parry, 2, 0.1f);
                Add(ObjToSpec(WeaponOneType), 50, 0.9f);
                break;

                case 2:
                Add(Specs.Arboreal_Path, 50, 0.9f);
                Add(Specs.Parry, 18, 0.2f);
                Add(ObjToSpec(WeaponOneType), 39, 0.8f);
                break;

                case 3:
                Add(Specs.Arboreal_Path, 48, 0.8f);
                Add(Specs.Parry, 10, 0.1f);
                Add(ObjToSpec(WeaponOneType), 44, 0.9f);
                break;
            }
        }
    }
}
