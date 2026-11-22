namespace DOL.GS
{
    public class SpiritmasterBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-22: one RvR build, Darkness 40, Suppression 26 and Summoning 25 (1,493 points, 1 unspent). Darkness 40 is
        /// the direct damage; Suppression 26 is the root at level 26 (the higher roots stay for the bots saved with the old builds);
        /// Summoning 25 is the pet. The controller of a Midgard party. The two older builds below stay for the bots already saved
        /// with them.
        /// </summary>
        public const uint HybridDarkness = 40, HybridSuppression = 26, HybridSummoning = 25;

        public SpiritmasterBotSpec(eSpecType spec)
        {
            SpecName = "SpiritmasterBotSpec";

            WeaponOneType = eObjectType.Staff;

            if (spec == eSpecType.HybridSpirit)
            {
                SpecType = eSpecType.HybridSpirit;
                Add(Specs.Darkness, HybridDarkness, 1.0f);
                Add(Specs.Suppression, HybridSuppression, 1.0f);
                Add(Specs.Summoning, HybridSummoning, 0.0f);
                return;
            }

            var randVariance = spec switch
            {
                eSpecType.DarkSpirit => 0,
                eSpecType.SuppSpirit => 1,
                _ => Util.Random(0, 1),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.DarkSpirit;
                Add(Specs.Darkness, 46, 1.0f);
                Add(Specs.Suppression, 26, 1.0f);
                Add(Specs.Summoning, 10, 0.0f);
                break;

                case 1:
                SpecType = eSpecType.SuppSpirit;
                Add(Specs.Suppression, 41, 1.0f);
                Add(Specs.Darkness, 35, 1.0f);
                Add(Specs.Summoning, 3, 0.0f);
                break;
            }
        }
    }
}
