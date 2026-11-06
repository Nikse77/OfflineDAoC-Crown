using DOL.GS.Spells;

namespace DOL.GS
{
    public class StatBuffECSEffect : ECSGameSpellEffect
    {
        public StatBuffECSEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }

        public override void OnStartEffect()
        {
            base.OnStartEffect();

            if (OwnerPlayer != null && GamePlayer.SelfBuffChargeIDs.Contains(SpellHandler.Spell.ID))
                OwnerPlayer.ActiveBuffCharges++;

            if (SpellHandler is not PropertyChangingSpell propertyChangingSpell)
                return;

            foreach (eProperty property in EffectHelper.GetPropertiesFromEffect(EffectType))
                { ApplyTrackedBonus(propertyChangingSpell.BonusCategory1, property, SpellHandler.Spell.Value, false); LogEnduranceRegen("add", property, propertyChangingSpell.BonusCategory1); }

            // Let's not bother checking the effect type and simply attempt to start every regeneration timer instead.
            // This will also update health, endurance, and power if they're above their max amount.
            Owner.StartHealthRegeneration();
            Owner.StartEnduranceRegeneration();
            Owner.StartPowerRegeneration();

            // "You feel more dexterous!"
            // "{0} looks more agile!"
            OnEffectStartsMsg(true, true, true);
        }

        public override void OnStopEffect()
        {
            base.OnStopEffect();

            if (OwnerPlayer != null && GamePlayer.SelfBuffChargeIDs.Contains(SpellHandler.Spell.ID))
                OwnerPlayer.ActiveBuffCharges--;

            if (SpellHandler is not PropertyChangingSpell propertyChangingSpell)
                return;

            // Only what this effect (or the one it replaced) really applied is taken back, once.
            bool hadBonus = !AppliedBonuses.IsEmpty;
            AppliedBonuses.Revert();
            foreach (eProperty property in EffectHelper.GetPropertiesFromEffect(EffectType))
                LogEnduranceRegen(hadBonus ? "subtract" : "subtract-nothing", property, propertyChangingSpell.BonusCategory1);

            // Let's not bother checking the effect type and simply attempt to start every regeneration timer instead.
            // This will also update health, endurance, and power if they're above their max amount.
            Owner.StartHealthRegeneration();
            Owner.StartEnduranceRegeneration();
            Owner.StartPowerRegeneration();

            // "Your agility returns to normal."
            // "{0} loses their graceful edge.""
            OnEffectExpiresMsg(true, false, true);
        }
    }
}
