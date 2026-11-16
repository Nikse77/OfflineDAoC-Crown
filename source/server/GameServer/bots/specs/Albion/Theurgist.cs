namespace DOL.GS
{
    public class TheurgistBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: the speed (Lissome Wind at 46) and the combat speed buff are in Path of Air, a base line, so the Theurgist
        /// has them at its character level. The builds are made on the quality of the attacks and the pets, and the points left over
        /// go to the two other lines (about 1,490 spec points at level 50).
        /// </summary>
        public TheurgistBotSpec(eSpecType spec)
        {
            SpecName = "TheurgistBotSpec";

            WeaponOneType = eObjectType.Staff;
            Is2H = true;

            var randVariance = spec switch
            {
                eSpecType.AirTheur => 0,
                eSpecType.IceTheur => 1,
                eSpecType.EarthTheur => 2,
                _ => Util.Random(2),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.AirTheur;
                Add(Specs.Wind_Magic, 45, 1.0f);
                Add(Specs.Earth_Magic, 21, 0.1f);
                Add(Specs.Cold_Magic, 21, 0.0f);
                break;

                case 1:
                SpecType = eSpecType.IceTheur;
                Add(Specs.Cold_Magic, 40, 1.0f);
                Add(Specs.Wind_Magic, 25, 0.1f);
                Add(Specs.Earth_Magic, 26, 0.0f);
                break;

                case 2:
                SpecType = eSpecType.EarthTheur;
                Add(Specs.Earth_Magic, 40, 1.0f);
                Add(Specs.Wind_Magic, 25, 0.1f);
                Add(Specs.Cold_Magic, 26, 0.0f);
                break;
            }
        }
    }
}
