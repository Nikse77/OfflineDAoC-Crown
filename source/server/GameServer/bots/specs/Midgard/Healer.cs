namespace DOL.GS
{
    public class HealerBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-21: one build, Mending 45, Augmentation 28 and Pacification 10. Mending 45 takes 1,034 of the 1,494 points of a Healer
        /// (a line at level n costs n (n + 1) / 2 - 1): the heals of realm and group up to 45, the three resurrections (15, 24, 40) and Spread
        /// Heal 30 and 39. Augmentation 28 takes 405: the group speed of 138% (from 25), the group combat speed buff of 28% (from 26), the realm one
        /// of 12% (from 20) and Strength/Constitution 28. Pacification takes the 54 points that are left, 10 levels (the points of a Healer end
        /// with one unspent, by a simulation of GameBot.SpendSpecPoints, made at once or levelled). The two lines have the ratio 1.0, so that
        /// they are raised together up to their caps, and Pacification, with the ratio 0.0, takes what is left over. The Mending base line (heals
        /// to 47) and the Pacification base line (mesmerize to 43) are free. It was two builds (Mending 41, Augmentation 35 or Pacification 35).
        /// </summary>
        public const uint MinimumMending = 45;

        public HealerBotSpec(eSpecType spec)
        {
            SpecName = "HealerBotSpec";

            WeaponOneType = eObjectType.Hammer;
            Is2H = Util.Random(1) == 0;

            SpecType = eSpecType.AugHealer;
            Add(Specs.Mending, MinimumMending, 1.0f);
            Add(Specs.Augmentation, 28, 1.0f);
            Add(Specs.Pacification, 10, 0.0f);
        }
    }
}
