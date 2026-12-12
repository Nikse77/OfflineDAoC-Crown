namespace DOL.GS
{
    public class SpeedEnhancementECSEffect : ECSGameSpellEffect
    {
        public SpeedEnhancementECSEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }

        // Pulse parents can retain an older child after a different singer
        // refreshes the same spell. This ownership flag must outlive the
        // temporary IsBeingReplaced message-suppression flag.
        internal bool IsSuperseded { get; set; }

        public override bool Enable()
        {
            return !Owner.IsStealthed && base.Enable();
        }

        public override void OnStartEffect()
        {
            base.OnStartEffect();
            double multiplier = SpellHandler.Spell.Value / 100.0;
            // Owner 2026-12-12: only the raid's march leader gets a reduced speed song while it leads; the base speed is the floor.
            int songClassId = SpellHandler.Caster switch
            {
                GamePlayer player => player.CharacterClass?.ID ?? 0,
                GameBot bot => bot.CharacterClass?.ID ?? 0,
                _ => 0,
            };
            if (RaidMarchLeaderSpeedSong.IsSpeedSongClass(songClassId) &&
                AutonomousRvrEventLayer.IsMarchLeader(Owner))
                multiplier = RaidMarchLeaderSpeedSong.Multiplier(multiplier, RaidProperties.RAID_MARCH_LEADER_SPEED_SONG_REDUCTION);
            Owner.BuffBonusMultCategory1.Set((int) eProperty.MaxSpeed, this, multiplier);
            Owner.OnMaxSpeedChange();
            OnEffectStartsMsg(true, true, true);
        }

        public override void OnStopEffect()
        {
            base.OnStopEffect();
            Owner.BuffBonusMultCategory1.Remove((int) eProperty.MaxSpeed, this);
            Owner.OnMaxSpeedChange();
        }

        public override bool FinalizeState(EffectListComponent.AddEffectResult result)
        {
            // Movement speed buffs are always disabled when applied to a stealthed target.
            if (EffectType is eEffect.MovementSpeedBuff && result is EffectListComponent.AddEffectResult.Added && Owner.IsStealthed)
                return base.FinalizeState(EffectListComponent.AddEffectResult.Disabled);
            else
                return base.FinalizeState(result);
        }
    }
}
