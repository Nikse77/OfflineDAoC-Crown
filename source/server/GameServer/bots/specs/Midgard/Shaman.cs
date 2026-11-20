namespace DOL.GS
{
    public class ShamanBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-20: three builds, a third each, all with Augmentation at 22 or more (the group endurance regeneration: Earth
        /// Invigoration, value 3, from 22; Greater, value 4, from 32) and Mending at 33 or more (Major Reconstruction, 307, from 33; Major
        /// Emendation, 387, from 42). The budget is the whole 1,494 points (a line at level n costs n (n + 1) / 2 - 1).
        /// 1 (Subterranean family): Mending 33, Augmentation 22, Subterranean 36 (1,477 points: Fungal Barb 201, Fungal Scum 128, Spore Storm).
        /// 2 (Augmentation family): Mending 33, Augmentation 32, Subterranean 28 (1,492: the build the Augmentation family already had).
        /// 3 (Mending family): Mending 42, Augmentation 22, Subterranean 25 (1,478: the heal of 387).
        /// Before: Mending 33 or 43, Augmentation 28 to 42 and Subterranean 6 to 32, four builds.
        /// </summary>
        public const uint MinimumMending = 33;
        public const uint MinimumAugmentation = 22;

        public ShamanBotSpec(eSpecType spec)
        {
            SpecName = "ShamanBotSpec";

            WeaponOneType = eObjectType.Hammer;
            Is2H = Util.Random(1) == 0;

            var randVariance = spec switch
            {
                eSpecType.SubtShaman => 0,
                eSpecType.AugShaman => 1,
                eSpecType.MendShaman => 2,
                _ => Util.Random(2),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.SubtShaman;
                Add(Specs.Mending, 33, 0.2f);
                Add(Specs.Augmentation, 22, 0.5f);
                Add(Specs.Subterranean, 36, 0.8f);
                break;

                case 1:
                SpecType = eSpecType.AugShaman;
                Add(Specs.Mending, 33, 0.2f);
                Add(Specs.Augmentation, 32, 0.8f);
                Add(Specs.Subterranean, 28, 0.5f);
                break;

                case 2:
                SpecType = eSpecType.MendShaman;
                Add(Specs.Mending, 42, 0.8f);
                Add(Specs.Augmentation, 22, 0.5f);
                Add(Specs.Subterranean, 25, 0.4f);
                break;
            }
        }
    }
}
