namespace DOL.GS
{
    public class SorcererBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: the speed (Amplify Balance at 46) and the single-target mesmerize (Superior Fascination at 50) are in Mind
        /// Twisting, a base line, so the Sorcerer has them at its character level. Mind Magic is trained for the area mesmerize of
        /// Domination (Veil of Senility at 34, 59 seconds; Shroud of Senility at 44, 72 seconds, radius 400): every build has it at 34
        /// or more. The points left go to the attack lines (Body: direct damage; Matter: damage over time). A third of the bots each.
        /// </summary>
        public SorcererBotSpec(eSpecType spec)
        {
            SpecName = "SorcererBotSpec";

            WeaponOneType = eObjectType.Staff;
            Is2H = true;

            var randVariance = spec switch
            {
                eSpecType.MindSorc => 2,
                eSpecType.BodySorc => 0,
                eSpecType.MatterSorc => 1,
                _ => Util.Random(2),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.BodySorc;
                Add(Specs.Mind_Magic, 34, 0.8f);
                Add(Specs.Body_Magic, 41, 1.0f);
                Add(Specs.Matter_Magic, 8, 0.0f);
                break;

                case 1:
                SpecType = eSpecType.MatterSorc;
                Add(Specs.Mind_Magic, 34, 0.8f);
                Add(Specs.Matter_Magic, 41, 1.0f);
                Add(Specs.Body_Magic, 8, 0.0f);
                break;

                case 2:
                SpecType = eSpecType.MindSorc;
                Add(Specs.Mind_Magic, 44, 1.0f);
                Add(Specs.Body_Magic, 31, 0.6f);
                Add(Specs.Matter_Magic, 4, 0.0f);
                break;
            }
        }
    }
}
