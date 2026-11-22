namespace DOL.GS
{
    public class HealerBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-22: two builds. The Mending Healer keeps Mending 45, Augmentation 28 and Pacification 10 (the heals and the
        /// resurrections of the realm and the group; 1 unspent). The Aug Healer takes Mending 33, Augmentation 42 and Pacification 7
        /// (the 16% Body, Spirit and Energy resistances at Augmentation 33, 36 and 37; 5 unspent): the second healer and the buffer
        /// of a Midgard party. A line at level n costs n (n + 1) / 2 - 1 of the 1,494 points of a Healer.
        /// </summary>
        public const uint MendingBuildMending = 45, AugBuildMending = 33;

        public HealerBotSpec(eSpecType spec)
        {
            SpecName = "HealerBotSpec";

            WeaponOneType = eObjectType.Hammer;
            Is2H = Util.Random(1) == 0;

            if (spec == eSpecType.AugHealer)
            {
                SpecType = eSpecType.AugHealer;
                Add(Specs.Mending, AugBuildMending, 1.0f);
                Add(Specs.Augmentation, 42, 1.0f);
                Add(Specs.Pacification, 7, 0.0f);
            }
            else
            {
                SpecType = eSpecType.MendHealer;
                Add(Specs.Mending, MendingBuildMending, 1.0f);
                Add(Specs.Augmentation, 28, 1.0f);
                Add(Specs.Pacification, 10, 0.0f);
            }
        }
    }
}
