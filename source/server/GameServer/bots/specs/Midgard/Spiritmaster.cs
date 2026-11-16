namespace DOL.GS
{
    public class SpiritmasterBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: only the builds with a mez of level 40 or more (Darkness 42 or more for the Umbral Wave, Suppression 40
        /// or more for Paralyze Spirit): the two Summoning builds were dropped, and the identical copies became one build each.
        /// </summary>
        public SpiritmasterBotSpec(eSpecType spec)
        {
            SpecName = "SpiritmasterBotSpec";

            WeaponOneType = eObjectType.Staff;

            var randVariance = spec switch
            {
                eSpecType.DarkSpirit => Util.Random(0, 1),
                eSpecType.SuppSpirit => Util.Random(2, 4),
                _ => Util.Random(4),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.DarkSpirit;
                Add(Specs.Darkness, 47, 1.0f);
                Add(Specs.Suppression, 5, 0.0f);
                Add(Specs.Summoning, 26, 0.1f);
                break;

                case 1:
                SpecType = eSpecType.DarkSpirit;
                Add(Specs.Darkness, 47, 1.0f);
                Add(Specs.Suppression, 26, 0.1f);
                Add(Specs.Summoning, 6, 0.0f);
                break;

                case 2:
                SpecType = eSpecType.SuppSpirit;
                Add(Specs.Darkness, 5, 0.0f);
                Add(Specs.Suppression, 49, 0.0f);
                Add(Specs.Summoning, 22, 0.1f);
                break;

                case 3:
                SpecType = eSpecType.SuppSpirit;
                Add(Specs.Darkness, 35, 0.1f);
                Add(Specs.Suppression, 41, 1.0f);
                Add(Specs.Summoning, 3, 0.0f);
                break;

                case 4:
                SpecType = eSpecType.SuppSpirit;
                Add(Specs.Darkness, 12, 0.0f);
                Add(Specs.Suppression, 43, 0.1f);
                Add(Specs.Summoning, 30, 1.0f);
                break;
            }
        }
    }
}
