namespace DOL.GS
{
    public class DruidBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: a Druid heals, so Regrowth first, the buffs (Nurture) next and a minimum for the pet (Nature 13 or 14,
        /// the third nature spirit at 12). Three builds: Regrowth 44, Regrowth 41 and Regrowth 32 (the first big heal, Greater
        /// Resuscitation, with Nurture 41). The family decides the build, a third each.
        /// </summary>
        public DruidBotSpec(eSpecType spec)
        {
            SpecName = "DruidBotSpec";
            Is2H = false;

            int randBaseWeap = Util.Random(1);

            switch (randBaseWeap)
            {
                case 0: WeaponOneType = eObjectType.Blades; break;
                case 1: WeaponOneType = eObjectType.Blunt; break;
            }

            var randVariance = spec switch
            {
                eSpecType.RegrowthDruid => 0,
                eSpecType.NurtureDruid => 2,
                eSpecType.NatureDruid => 1,
                _ => Util.Random(2),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.RegrowthDruid;
                Add(Specs.Regrowth, 44, 1.0f);
                Add(Specs.Nurture, 28, 0.5f);
                Add(Specs.Nature, 13, 0.1f);
                break;

                case 1:
                SpecType = eSpecType.NatureDruid;
                Add(Specs.Regrowth, 41, 1.0f);
                Add(Specs.Nurture, 32, 0.5f);
                Add(Specs.Nature, 14, 0.1f);
                break;

                case 2:
                SpecType = eSpecType.NurtureDruid;
                Add(Specs.Regrowth, 32, 0.7f);
                Add(Specs.Nurture, 41, 1.0f);
                Add(Specs.Nature, 14, 0.1f);
                break;
            }
        }
    }
}
