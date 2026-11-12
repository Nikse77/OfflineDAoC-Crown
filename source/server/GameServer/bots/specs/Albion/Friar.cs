namespace DOL.GS
{
    public class FriarBotSpec : BotSpec
    {
        /// <summary>The Rejuvenation every Friar build trains to at level 50 (cap and share of the level it is funded for).</summary>
        public const uint MinimumRejuvenation = 24;
        public const float MinimumRejuvenationRatio = 0.5f;

        public FriarBotSpec(eSpecType spec)
        {
            SpecName = "FriarBotSpec";

            WeaponOneType = eObjectType.Staff;
            Is2H = true;

            var randVariance = spec switch
            {
                eSpecType.StaffFriar => Util.Random(0, 4),
                eSpecType.RejuvFriar => Util.Random(5, 7),
                eSpecType.EnhanceFriar => 8,
                _ => Util.Random(8),
            };

            switch (randVariance)
            {
                // Owner 2026-11-12: every Friar build keeps Rejuvenation at 24 or more (ratio 0.5 reaches it by level 48), so its
                // heals are worth casting in an RvR healer place: with Rejuvenation 2 the best heal was 6 hit points. The other lines
                // give up the points: the whole build costs what it did (about 2,200 spec points at level 50).
                case 0:
                SpecType = eSpecType.StaffFriar;
                Add(Specs.Rejuvenation, MinimumRejuvenation, MinimumRejuvenationRatio);
                Add(Specs.Enhancement, 35, 0.8f);
                Add(Specs.Staff, 49, 0.9f);
                Add(Specs.Parry, 11, 0.1f);
                break;

                case 1:
                SpecType = eSpecType.StaffFriar;
                Add(Specs.Rejuvenation, MinimumRejuvenation, MinimumRejuvenationRatio);
                Add(Specs.Enhancement, 40, 0.8f);
                Add(Specs.Staff, 45, 0.9f);
                Add(Specs.Parry, 11, 0.1f);
                break;

                case 2:
                SpecType = eSpecType.StaffFriar;
                Add(Specs.Rejuvenation, MinimumRejuvenation, MinimumRejuvenationRatio);
                Add(Specs.Enhancement, 39, 0.8f);
                Add(Specs.Staff, 45, 0.9f);
                Add(Specs.Parry, 14, 0.2f);
                break;

                case 3:
                SpecType = eSpecType.StaffFriar;
                Add(Specs.Rejuvenation, MinimumRejuvenation, MinimumRejuvenationRatio);
                Add(Specs.Enhancement, 45, 0.9f);
                Add(Specs.Staff, 39, 0.8f);
                Add(Specs.Parry, 14, 0.2f);
                break;

                case 4:
                SpecType = eSpecType.StaffFriar;
                Add(Specs.Rejuvenation, MinimumRejuvenation, MinimumRejuvenationRatio);
                Add(Specs.Enhancement, 43, 0.9f);
                Add(Specs.Staff, 40, 0.8f);
                Add(Specs.Parry, 17, 0.2f);
                break;

                case 5:
                SpecType = eSpecType.RejuvFriar;
                Add(Specs.Rejuvenation, 44, 0.9f);
                Add(Specs.Enhancement, 37, 0.8f);
                Add(Specs.Staff, 29, 0.2f);
                Add(Specs.Parry, 13, 0.1f);
                break;

                case 6:
                SpecType = eSpecType.RejuvFriar;
                Add(Specs.Rejuvenation, 34, 0.8f);
                Add(Specs.Enhancement, 37, 0.5f);
                Add(Specs.Staff, 39, 0.3f);
                Add(Specs.Parry, 16, 0.1f);
                break;

                case 7:
                SpecType = eSpecType.RejuvFriar;
                Add(Specs.Rejuvenation, 44, 0.8f);
                Add(Specs.Enhancement, 47, 0.5f);
                Add(Specs.Staff, 13, 0.2f);
                Add(Specs.Parry, 4, 0.1f);
                break;

                case 8:
                SpecType = eSpecType.EnhanceFriar;
                Add(Specs.Rejuvenation, MinimumRejuvenation, MinimumRejuvenationRatio);
                Add(Specs.Enhancement, 49, 0.8f);
                Add(Specs.Staff, 34, 0.5f);
                Add(Specs.Parry, 13, 0.1f);
                break;
            }
        }
    }
}
