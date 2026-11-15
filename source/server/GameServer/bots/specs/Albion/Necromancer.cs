namespace DOL.GS
{
    public class NecromancerBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-15: no Painworking build; half the Necromancers have the Greater Necroservant and the power drain up to Gift of
        /// Force, the other half the Abomination and a smaller Deathsight. About 1,490 spec points at level 50.
        /// </summary>
        public NecromancerBotSpec(eSpecType spec)
        {
            SpecName = "NecromancerBotSpec";
            WeaponOneType = eObjectType.Staff;
            Is2H = true;

            if (spec == eSpecType.DeathServantNecro)
            {
                // The Abomination (Death Servant 45) first; Deathsight keeps Lifeforce Vacuum and Gift of Essence.
                SpecType = eSpecType.DeathServantNecro;
                Add(Specs.Death_Servant, 45, 1.0f);
                Add(Specs.Deathsight, 29, 0.5f);
                return;
            }

            // The Greater Necroservant (Death Servant 32) and Deathsight 43: Spirit Vacuum, Gift of Force and Theft of Energy.
            SpecType = eSpecType.DeathsightNecro;
            Add(Specs.Death_Servant, 32, 1.0f);
            Add(Specs.Deathsight, 43, 0.9f);
            Add(Specs.Painworking, 6, 0.0f);
        }
    }
}
