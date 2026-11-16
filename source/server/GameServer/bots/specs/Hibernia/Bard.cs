namespace DOL.GS
{
    public class BardBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: three builds, all with the top speed song (Nurture 43, Clear Horizon), the health regeneration song of
        /// the second rank from the top (Regrowth 25, Psalm of Healing) and a weapon style (the weapon line from 9). The Regrowth
        /// family gets the healer build; the others the music build or the balanced one.
        /// </summary>
        public BardBotSpec(eSpecType spec = eSpecType.None)
        {
            SpecName = "BardBotSpec";

            WeaponOneType = Util.Random(1) == 0 ? eObjectType.Blades : eObjectType.Blunt;
            SpecType = eSpecType.Instrument;

            int randVariance = spec switch
            {
                eSpecType.RegrowthBard => 2,
                _ => Util.Random(2),
            };

            switch (randVariance)
            {
                case 0:
                Add(Specs.Nurture, 43, 0.9f);
                Add(Specs.Music, 42, 0.8f);
                Add(Specs.Regrowth, 25, 0.5f);
                Add(ObjToSpec(WeaponOneType), 9, 0.1f);
                break;

                case 1:
                Add(Specs.Nurture, 43, 0.9f);
                Add(Specs.Music, 37, 0.6f);
                Add(Specs.Regrowth, 25, 0.5f);
                Add(ObjToSpec(WeaponOneType), 22, 0.1f);
                break;

                case 2:
                Add(Specs.Nurture, 43, 0.9f);
                Add(Specs.Regrowth, 37, 0.8f);
                Add(Specs.Music, 28, 0.4f);
                Add(ObjToSpec(WeaponOneType), 18, 0.1f);
                break;
            }
        }
    }
}
