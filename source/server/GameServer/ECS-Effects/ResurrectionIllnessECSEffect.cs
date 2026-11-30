namespace DOL.GS
{
    public class ResurrectionIllnessECSGameEffect : ECSGameSpellEffect
    {
        /// <summary>True for a real player or a player-like bot, which suffers resurrection illness.</summary>
        public static bool UsesPlayerResurrectionIllness(GameLiving living) => GameLiving.IsPlayerLike(living);

        public ResurrectionIllnessECSGameEffect(in ECSGameEffectInitParams initParams) : base(initParams)
        {
            if (!UsesPlayerResurrectionIllness(Owner))
                return;

            // Overwrite Duration. Higher level rez spells reduce duration of rez sick.
            if (Owner.TempProperties.GetAllProperties().Contains(GamePlayer.RESURRECT_REZ_SICK_EFFECTIVENESS))
            {
                double rezSickEffectiveness = Owner.TempProperties.GetProperty<double>(GamePlayer.RESURRECT_REZ_SICK_EFFECTIVENESS);
                Owner.TempProperties.RemoveProperty(GamePlayer.RESURRECT_REZ_SICK_EFFECTIVENESS);
                Duration = (int) (initParams.Duration * rezSickEffectiveness);
            }

            if (Owner.GetModified(eProperty.ResIllnessReduction) > 0)
                Duration = initParams.Duration * (100 - Owner.GetModified(eProperty.ResIllnessReduction)) / 100;
        }

        public override void OnStartEffect()
        {
            if (!UsesPlayerResurrectionIllness(Owner))
                return;

            Owner.Effectiveness -= SpellHandler.Spell.Value * 0.01;

            if (Owner is GamePlayer player)
            {
                player.Out.SendUpdateWeaponAndArmorStats();
                player.Out.SendStatusUpdate();
            }
        }

        public override void OnStopEffect()
        {
            if (!UsesPlayerResurrectionIllness(Owner))
                return;

            Owner.Effectiveness += SpellHandler.Spell.Value * 0.01;

            if (Owner is GamePlayer player)
            {
                player.Out.SendUpdateWeaponAndArmorStats();
                player.Out.SendStatusUpdate();
            }
        }
    }
}
