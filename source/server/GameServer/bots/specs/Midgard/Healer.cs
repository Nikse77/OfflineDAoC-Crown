namespace DOL.GS
{
    public class HealerBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-20: the Healer's Mending is at least 41 in both builds (Greater Reconstruction, 549, from 41; the second group
        /// heal and Remigration from Valhalla from 39 and 40). It used to be 29 to 31, so no Healer had them. The budget is the whole 1,494
        /// points (a line at level n costs n (n + 1) / 2 - 1): Mending 41 takes 860.
        /// Build A (two thirds, the Augmentation family): Augmentation 35 (group speed 146%, Amplified Celerity 31%) and the Pacification
        /// points that are left (3). Build B (a third, the Pacification family): Pacification 35 (the power regeneration up to Purity of
        /// Contemplation, Harmonize Area, Interrupt Charge) and the Augmentation points that are left (3). The Mending base line (heals
        /// to 47) and the Pacification base line (mesmerize to 43) are free.
        /// </summary>
        public const uint MinimumMending = 41;

        public HealerBotSpec(eSpecType spec)
        {
            SpecName = "HealerBotSpec";

            WeaponOneType = eObjectType.Hammer;
            Is2H = Util.Random(1) == 0;

            // With no family: two rolls of three give the Augmentation build, one the Pacification one.
            bool pacification = spec switch
            {
                eSpecType.PacHealer => true,
                eSpecType.AugHealer => false,
                _ => Util.Random(2) == 2,
            };

            if (pacification)
            {
                SpecType = eSpecType.PacHealer;
                Add(Specs.Mending, MinimumMending, 1.0f);
                Add(Specs.Pacification, 35, 0.8f);
                Add(Specs.Augmentation, 3, 0.1f);
            }
            else
            {
                SpecType = eSpecType.AugHealer;
                Add(Specs.Mending, MinimumMending, 1.0f);
                Add(Specs.Augmentation, 35, 0.8f);
                Add(Specs.Pacification, 3, 0.1f);
            }
        }
    }
}
