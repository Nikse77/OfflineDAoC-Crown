namespace DOL.GS
{
    public class HealerBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: three builds, from the usual Midgard healer setups (31 Mending / 28 Augmentation / 34 Pacification costs
        /// the whole 1,494 points). The Mending base line (heals to 47) and the Pacification base line (mesmerize to 43) are free; the
        /// speed is in the Augmentation spec (146% at 35, 153% at 45). The Pacification family has the first build, the Augmentation
        /// family the other two (half each).
        /// </summary>
        public HealerBotSpec(eSpecType spec)
        {
            SpecName = "HealerBotSpec";

            WeaponOneType = eObjectType.Hammer;
            Is2H = Util.Random(1) == 0;

            var randVariance = spec switch
            {
                eSpecType.PacHealer => 0,
                eSpecType.AugHealer => Util.Random(1, 2),
                _ => Util.Random(2),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.PacHealer;
                Add(Specs.Pacification, 34, 1.0f);
                Add(Specs.Mending, 31, 0.6f);
                Add(Specs.Augmentation, 28, 0.5f);
                break;

                case 1:
                SpecType = eSpecType.AugHealer;
                Add(Specs.Augmentation, 35, 0.8f);
                Add(Specs.Mending, 31, 0.5f);
                Add(Specs.Pacification, 26, 0.1f);
                break;

                case 2:
                SpecType = eSpecType.AugHealer;
                Add(Specs.Augmentation, 45, 0.9f);
                Add(Specs.Mending, 29, 0.5f);
                Add(Specs.Pacification, 6, 0.1f);
                break;
            }
        }
    }
}
