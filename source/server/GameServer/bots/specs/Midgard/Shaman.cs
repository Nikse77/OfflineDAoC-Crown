namespace DOL.GS
{
    public class ShamanBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: four builds. Of the Augmentation builds that differed little (Subterranean 5, 7 and 12) only the one with
        /// Subterranean 7 is kept; the two identical copies of the Augmentation 32 build became one; the Subterranean build with
        /// Augmentation 8 was dropped.
        /// </summary>
        public ShamanBotSpec(eSpecType spec)
        {
            SpecName = "ShamanBotSpec";

            WeaponOneType = eObjectType.Hammer;
            Is2H = Util.Random(1) == 0;

            var randVariance = spec switch
            {
                eSpecType.AugShaman => Util.Random(0, 1),
                eSpecType.SubtShaman => 2,
                eSpecType.MendShaman => 3,
                _ => Util.Random(3),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.AugShaman;
                Add(Specs.Mending, 33, 0.2f);
                Add(Specs.Augmentation, 32, 0.8f);
                Add(Specs.Subterranean, 28, 0.5f);
                break;

                case 1:
                SpecType = eSpecType.AugShaman;
                Add(Specs.Mending, 33, 0.5f);
                Add(Specs.Augmentation, 42, 0.8f);
                Add(Specs.Subterranean, 7, 0.0f);
                break;

                case 2:
                SpecType = eSpecType.SubtShaman;
                Add(Specs.Mending, 33, 0.2f);
                Add(Specs.Augmentation, 28, 0.5f);
                Add(Specs.Subterranean, 32, 0.8f);
                break;

                case 3:
                SpecType = eSpecType.MendShaman;
                Add(Specs.Mending, 43, 0.8f);
                Add(Specs.Augmentation, 32, 0.5f);
                Add(Specs.Subterranean, 6, 0.0f);
                break;
            }
        }
    }
}
