using DOL.Database;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;
using DOL.GS.PropertyCalc;
using DOL.GS.Spells;

namespace DOL.GS
{
    /// <summary>
    /// Spell-Based Effect
    /// </summary>
    public class ECSGameSpellEffect : ECSGameEffect, IConcentrationEffect, IPooledList<ECSGameSpellEffect>
    {
        public new ISpellHandler SpellHandler;
        string IConcentrationEffect.Name => Name;
        ushort IConcentrationEffect.Icon => Icon;
        byte IConcentrationEffect.Concentration => SpellHandler.Spell.Concentration;
        public override ushort Icon => SpellHandler.Spell.EffectIcon;
        public override string Name => SpellHandler.Spell.Name;
        public override bool HasPositiveEffect => SpellHandler != null && SpellHandler.HasPositiveEffect;
        public bool IsAllowedToPulse => NextTick > 0 && PulseFreq > 0;

        public ECSGameSpellEffect(in ECSGameEffectInitParams initParams) : base(initParams)
        {
            SpellHandler = initParams.SpellHandler;
            Spell spell = SpellHandler.Spell;
            EffectType = EffectHelper.GetEffectFromSpell(SpellHandler.Spell);
            PulseFreq = spell.Frequency;

            if (spell.IsSnare)
            {
                PulseFreq = 250;
                NextTick = 1 + Duration / 2 + StartTick + PulseFreq;

                // Special case for focus snares (BD) since they share the same spell type as normal snares.
                TriggersImmunity = EffectHelper.GetImmunityEffectFromSpell(spell) is not eEffect.Unknown && !spell.IsFocus;
            }
            else if (spell.IsConcentration)
            {
                PulseFreq = 2500;
                NextTick = StartTick + PulseFreq;
            }
            else if (PulseFreq > 0)
                NextTick = StartTick;
        }

        public override bool IsConcentrationEffect()
        {
            return SpellHandler.Spell.IsConcentration;
        }

        public override bool ShouldBeAddedToConcentrationList()
        {
            return SpellHandler.Spell.IsConcentration || EffectType == eEffect.Pulse;
        }

        public override bool ShouldBeRemovedFromConcentrationList()
        {
            return SpellHandler.Spell.IsConcentration || EffectType == eEffect.Pulse;
        }

        public override void TryApplyImmunity()
        {
            // Only handle players. NPCs have their own immunity logic.
            if (AppliedImmunityType is not ImmunityType.Player)
                return;

            // Owner 2026-11-14: a summoned pet's stun gives the stun immunity too (a Theurgist's air pet used to stun the same player or
            // bot again and again: the 2026-11-12 change set TriggersImmunity, but this method still skipped a pet's stun).
            if (SpellHandler is UnresistableStunSpellHandler)
                return;

            ECSGameEffectFactory.Create(new(Owner, ImmunityDuration, Effectiveness, SpellHandler), (int) PulseFreq, static (in i, pulseFreq) => new ECSImmunityEffect(i, pulseFreq));
        }

        public override DbPlayerXEffect GetSavedEffect()
        {
            if (SpellHandler?.Spell == null)
                return null;

            DbPlayerXEffect eff = new()
            {
                Var1 = SpellHandler.Spell.ID,
                Var2 = Effectiveness,
                Var3 = (int) SpellHandler.Spell.Value,
                IsHandler = true,
                SpellLine = SpellHandler.SpellLine.KeyName
            };

            if (Duration > 0)
                eff.Duration = (int) (ExpireTick - GameLoop.GameLoopTime);

            return eff;
        }

        protected static IPropertyIndexer GetPropertyIndexer(GameLiving target, eBuffBonusCategory buffBonusCategory)
        {
            return buffBonusCategory switch
            {
                eBuffBonusCategory.BaseBuff => target.BaseBuffBonusCategory,
                eBuffBonusCategory.SpecBuff => target.SpecBuffBonusCategory,
                eBuffBonusCategory.AbilityBuff => target.AbilityBonus,
                eBuffBonusCategory.OtherBuff => target.OtherBonus,
                eBuffBonusCategory.Debuff => target.DebuffCategory,
                eBuffBonusCategory.SpecDebuff => target.SpecDebuffCategory,
                _ => null,
            };
        }

        private static readonly DOL.Logging.Logger RegenLog = DOL.Logging.LoggerManager.Create(typeof(ECSGameSpellEffect));

        /// <summary>
        /// Owner 2026-11-06: a sorcerer with two paladins in the group ends with a negative endurance regeneration bonus and
        /// the endurance bar stays at zero. A line names the effect, its caster and state, and the total, but only when that
        /// total goes below zero (it never should), so the sequence that unbalances it is readable. Diagnostics only.
        /// </summary>
        protected void LogEnduranceRegen(string what, eProperty property, eBuffBonusCategory category)
        {
            if (property is not eProperty.EnduranceRegenerationAmount || Owner is not (GamePlayer or GameBot))
                return;

            try
            {
                if (GetPropertyIndexer(Owner, category)?[property] is not < 0)
                    return;

                RegenLog.Info($"ENDURANCE_REGEN_BONUS what={what} owner=\"{Owner.Name}\" caster=\"{SpellHandler?.Caster?.Name}\" " +
                              $"spell=\"{SpellHandler?.Spell?.Name}\" id={SpellHandler?.Spell?.ID} value={SpellHandler?.Spell?.Value} " +
                              $"effectiveness={Effectiveness:0.##} category={category} state={(IsDisabled ? "disabled" : IsActive ? "active" : "other")} " +
                              $"replaced={IsBeingReplaced} instance={GetHashCode()} total={GetPropertyIndexer(Owner, category)?[property]}");
            }
            catch (System.Exception)
            {
                // A log line must never stop an effect.
            }
        }

        /// <summary>Applies this effect's bonus, or raises the one a live effect of the same spell holds (see <see cref="StatBonusBook"/>).</summary>
        protected void ApplyTrackedBonus(eBuffBonusCategory bonusCategory, eProperty property, double value, bool isSubtracted)
        {
            if (property is eProperty.Undefined || Owner?.effectListComponent == null)
                return;

            int effectiveValue = EffectiveBonus(Owner, bonusCategory, property, isSubtracted ? -value : value, Effectiveness);
            Owner.effectListComponent.StatBonuses.TryApply(SpellHandler.Spell.ID, property, bonusCategory,
                GetPropertyIndexer(Owner, bonusCategory), effectiveValue);
        }

        /// <summary>The value of a bonus of this spell at the given effectiveness (no log line).</summary>
        public static int ScaledBonus(double spellValue, double effectiveness, bool isSubtracted) =>
            (int) ((isSubtracted ? -spellValue : spellValue) * effectiveness);

        /// <summary>This effect ended: the bonus is taken back, or settles on the strongest live effect of the same spell that is left.</summary>
        protected void ReleaseTrackedBonus(eBuffBonusCategory bonusCategory, eProperty property, bool isSubtracted)
        {
            if (property is eProperty.Undefined || Owner?.effectListComponent == null)
                return;

            int spellId = SpellHandler.Spell.ID;
            Owner.effectListComponent.StatBonuses.TryRelease(spellId, property, bonusCategory, GetPropertyIndexer(Owner, bonusCategory),
                () => Owner.effectListComponent.StrongestOtherActiveBonus(this, spellId, isSubtracted));
        }

        /// <summary>The value a bonus really has on its owner (the value is signed), with the detailed combat log line.</summary>
        private static int EffectiveBonus(GameLiving owner, eBuffBonusCategory bonusCategory, eProperty property, double value, double effectiveness)
        {
            int effectiveValue = (int) (value * effectiveness);

            if (owner is GamePlayer player && player.UseDetailedCombatLog)
                player.Out.SendMessage($"BonusCategory: {bonusCategory} | Property: {property}\nValue: {value:0.##} | Effectiveness: {effectiveness:0.##} | EffectiveValue: {effectiveValue}", eChatType.CT_DamageAdd, eChatLoc.CL_SystemWindow);

            return effectiveValue;
        }

        protected static int ApplyBonus(GameLiving owner, eBuffBonusCategory bonusCategory, eProperty property, double value, double effectiveness, bool isSubtracted)
        {
            if (property is eProperty.Undefined)
                return 0;

            if (isSubtracted)
                value = -value;

            int effectiveValue = EffectiveBonus(owner, bonusCategory, property, value, effectiveness);

            GetPropertyIndexer(owner, bonusCategory)[property] += effectiveValue;
            return effectiveValue;
        }
    }
}
