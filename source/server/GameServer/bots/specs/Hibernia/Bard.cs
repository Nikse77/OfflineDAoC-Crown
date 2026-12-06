namespace DOL.GS
{
    public class BardBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: two builds, each spending every point (about 2,220 at level 50), both with the top speed song and the
        /// top endurance regeneration song (Nurture 43). A Bard in a group (gamebot or companion) fights with its spells and keeps its
        /// instrument (BotBrain.PrefersSpellRange): Music is its attack, the direct damage songs to 114 at 44 and the area mesmerizes,
        /// and the weapon is the fallback (a weapon style) for a solo Bard. The first build is the attack one (Music 44, Regrowth 18 for the resurrection
        /// at 16), the Regrowth family gets the second (Music 40, Regrowth 25, the second health regeneration song from the top).
        /// </summary>
        public BardBotSpec(eSpecType spec = eSpecType.None)
        {
            SpecName = "BardBotSpec";

            WeaponOneType = Util.Random(1) == 0 ? eObjectType.Blades : eObjectType.Blunt;
            SpecType = eSpecType.Instrument;

            int randVariance = spec switch
            {
                eSpecType.RegrowthBard => 1,
                _ => Util.Random(1),
            };

            switch (randVariance)
            {
                case 0:
                Add(Specs.Nurture, 43, 0.9f);
                Add(Specs.Music, 44, 0.8f);
                Add(Specs.Regrowth, 18, 0.3f);
                Add(ObjToSpec(WeaponOneType), 15, 0.1f);
                break;

                case 1:
                Add(Specs.Nurture, 43, 0.9f);
                Add(Specs.Music, 40, 0.8f);
                Add(Specs.Regrowth, 25, 0.5f);
                Add(ObjToSpec(WeaponOneType), 16, 0.1f);
                break;
            }
        }
    }
}
