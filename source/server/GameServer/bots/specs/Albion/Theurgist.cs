namespace DOL.GS
{
    public class TheurgistBotSpec : BotSpec
    {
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

            // Owner 2026-11-15: every build keeps Wind Magic at 36 or more (Lissome Wind, the group speed 147; the Air build has Lissome
            // Wind (Major) at 46 and the Confusing Storm mesmerize at 49). About 1,490 spec points at level 50.
            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.AirTheur;
                Add(Specs.Earth_Magic, 22, 0.1f);
                Add(Specs.Wind_Magic, 49, 1.0f);
                break;

                case 1:
                SpecType = eSpecType.IceTheur;
                Add(Specs.Earth_Magic, 4, 0.0f);
                Add(Specs.Cold_Magic, 40, 1.0f);
                Add(Specs.Wind_Magic, 36, 0.5f);
                break;

                case 2:
                SpecType = eSpecType.EarthTheur;
                Add(Specs.Earth_Magic, 40, 1.0f);
                Add(Specs.Cold_Magic, 4, 0.0f);
                Add(Specs.Wind_Magic, 36, 0.5f);
                break;
            }
        }
    }
}
