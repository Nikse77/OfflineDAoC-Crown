namespace DOL.GS
{
    public class SorcererBotSpec : BotSpec
    {
        public SorcererBotSpec(eSpecType spec)
        {
            SpecName = "SorcererBotSpec";

            WeaponOneType = eObjectType.Staff;
            Is2H = true;

            var randVariance = spec switch
            {
                eSpecType.MindSorc => Util.Random(0, 3),
                eSpecType.BodySorc => Util.Random(4, 6),
                eSpecType.MatterSorc => Util.Random(7, 8),
                _ => Util.Random(8),
            };

            // Owner 2026-11-15: every build keeps Mind Magic at 36 or more (Fascination mesmerize at 31, the group speed Amplify
            // Equilibrium at 36); the Body and Matter builds spend the rest. About 1,490 spec points at level 50.
            switch (randVariance)
            {
                case 0:
                case 1:
                SpecType = eSpecType.MindSorc;
                Add(Specs.Matter_Magic, 8, 0.0f);
                Add(Specs.Body_Magic, 30, 0.6f);
                Add(Specs.Mind_Magic, 44, 0.8f);
                break;

                case 2:
                SpecType = eSpecType.MindSorc;
                Add(Specs.Matter_Magic, 26, 0.5f);
                Add(Specs.Body_Magic, 5, 0.0f);
                Add(Specs.Mind_Magic, 47, 0.8f);
                break;

                case 3:
                SpecType = eSpecType.MindSorc;
                Add(Specs.Matter_Magic, 5, 0.0f);
                Add(Specs.Body_Magic, 22, 0.6f);
                Add(Specs.Mind_Magic, 49, 0.8f);
                break;

                case 4:
                case 5:
                SpecType = eSpecType.BodySorc;
                Add(Specs.Matter_Magic, 9, 0.0f);
                Add(Specs.Body_Magic, 39, 0.6f);
                Add(Specs.Mind_Magic, 36, 0.8f);
                break;

                case 6:
                SpecType = eSpecType.BodySorc;
                Add(Specs.Body_Magic, 36, 0.6f);
                Add(Specs.Mind_Magic, 40, 0.8f);
                break;

                case 7:
                case 8:
                SpecType = eSpecType.MatterSorc;
                Add(Specs.Matter_Magic, 39, 0.8f);
                Add(Specs.Body_Magic, 9, 0.0f);
                Add(Specs.Mind_Magic, 36, 0.8f);
                break;
            }
        }
    }
}
