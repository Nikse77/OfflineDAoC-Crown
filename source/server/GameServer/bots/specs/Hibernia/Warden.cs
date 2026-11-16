namespace DOL.GS
{
    public class WardenBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: every build has a weapon (a weapon style): the Regrowth build with none was dropped. Three builds,
        /// two Nurture (weapon 33 and 27) and the Battle one.
        /// </summary>
        public WardenBotSpec(eSpecType spec)
        {
            SpecName = "WardenBotSpec";
            Is2H = false;

            int randBaseWeap = Util.Random(1);

            switch (randBaseWeap)
            {
                case 0: WeaponOneType = eObjectType.Blades; break;
                case 1: WeaponOneType = eObjectType.Blunt; break;
            }

            var randVariance = spec switch
            {
                eSpecType.NurtureWarden => Util.Random(0, 1),
                eSpecType.BattleWarden => 2,
                _ => Util.Random(2),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.NurtureWarden;
                Add(ObjToSpec(WeaponOneType), 33, 0.6f);
                Add(Specs.Nurture, 45, 0.9f);
                Add(Specs.Regrowth, 33, 0.5f);
                Add(Specs.Parry, 10, 0.1f);
                break;

                case 1:
                SpecType = eSpecType.NurtureWarden;
                Add(ObjToSpec(WeaponOneType), 27, 0.3f);
                Add(Specs.Nurture, 49, 0.9f);
                Add(Specs.Regrowth, 33, 0.4f);
                Add(Specs.Parry, 10, 0.0f);
                break;

                case 2:
                SpecType = eSpecType.BattleWarden;
                Add(ObjToSpec(WeaponOneType), 26, 0.7f);
                Add(Specs.Nurture, 49, 0.9f);
                Add(Specs.Regrowth, 33, 0.3f);
                Add(Specs.Parry, 12, 0.1f);
                break;
            }
        }
    }
}
