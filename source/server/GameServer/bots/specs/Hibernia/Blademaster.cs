namespace DOL.GS
{
    public class BlademasterBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: one build, Celtic Dual. The "Celtic Dual and shield" build was dropped: with two weapons in the hands the
        /// shield is never used, and the two identical copies of the other build became one.
        /// </summary>
        public BlademasterBotSpec(eSpecType spec)
        {
            SpecName = "BlademasterBotSpec";
            Is2H = false;

            int randBaseWeap = Util.Random(2);

            switch (randBaseWeap)
            {
                case 0: WeaponOneType = eObjectType.Blades; break;
                case 1: WeaponOneType = eObjectType.Piercing; break;
                case 2: WeaponOneType = eObjectType.Blunt; break;
            }

            SpecType = eSpecType.DualWield;
            Add(ObjToSpec(WeaponOneType), 50, 0.8f);
            Add(Specs.Celtic_Dual, 50, 1.0f);
            Add(Specs.Parry, 28, 0.2f);
        }
    }
}
