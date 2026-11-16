namespace DOL.GS
{
    public class MercenaryBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: one build, two weapons (Dual Wield). The builds with a shield were dropped: the Mercenary fights with two
        /// weapons, so a shield spec makes no sense. About 2,980 spec points at level 50: 50 / 50 / 28 is what they buy.
        /// </summary>
        public MercenaryBotSpec(eSpecType spec)
        {
            SpecName = "MercenaryBotSpec";

            int randBaseWeap = Util.Random(2);

            switch (randBaseWeap)
            {
                case 0: WeaponOneType = eObjectType.SlashingWeapon; break;
                case 1: WeaponOneType = eObjectType.ThrustWeapon; break;
                case 2: WeaponOneType = eObjectType.CrushingWeapon; break;
            }

            SpecType = eSpecType.DualWield;
            Add(ObjToSpec(WeaponOneType), 50, 0.8f);
            Add(Specs.Dual_Wield, 50, 1.0f);
            Add(Specs.Parry, 28, 0.2f);
        }
    }
}
