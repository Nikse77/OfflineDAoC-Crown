namespace DOL.GS
{
    public class SpiritmasterBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-21: two builds. Darkness 46 and Suppression 26, the rest in Summoning; or Suppression 41 and Darkness 35, the rest in
        /// Summoning (each has a mez of level 40 or more: Darkness 42 or more for the Umbral Wave, Suppression 40 or more for Paralyze Spirit,
        /// owner 2026-11-16). The two main lines have the ratio 1.0, so that both are raised together up to their caps, and Summoning, with the
        /// ratio 0.0, takes what is left over. A Spiritmaster has 1,494 points at level 50 (GameBot.SpecPointsForLevel) and a level costs its
        /// number in points. By a simulation of GameBot.SpendSpecPoints, made at once or levelled: Darkness 46, Suppression 26, Summoning 10
        /// (the cap of Summoning is its 10: with a higher one Summoning takes points the two main lines still need while the bot is made), 10
        /// points unspent; Suppression 41, Darkness 35, Summoning 3, none unspent.
        /// </summary>
        public SpiritmasterBotSpec(eSpecType spec)
        {
            SpecName = "SpiritmasterBotSpec";

            WeaponOneType = eObjectType.Staff;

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
