namespace DOL.GS
{
    public class ShamanBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-22: one RvR build, Augmentation 39, Subterranean 37 and Mending 4 (1,490 points, 4 unspent). Augmentation
        /// 39 gives the 16% Cold, Heat and Matter resistances (35, 30 and 38) and the group endurance regeneration; Subterranean 37
        /// gives the root and the damage over time; Mending 4 leaves the base heals of the Mending line. The controller and buffer of
        /// a Midgard party. The older Mending/Augmentation/Subterranean families below stay for the bots already saved with them.
        /// </summary>
        public const uint ControllerAugmentation = 39, ControllerSubterranean = 37, ControllerMending = 4;

        public ShamanBotSpec(eSpecType spec)
        {
            SpecName = "ShamanBotSpec";

            WeaponOneType = eObjectType.Hammer;
            Is2H = Util.Random(1) == 0;

            if (spec == eSpecType.ControllerShaman)
            {
                SpecType = eSpecType.ControllerShaman;
                Add(Specs.Augmentation, ControllerAugmentation, 1.0f);
                Add(Specs.Subterranean, ControllerSubterranean, 1.0f);
                Add(Specs.Mending, ControllerMending, 0.0f);
                return;
            }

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
