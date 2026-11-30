using DOL.GS.Effects;

namespace DOL.GS.Spells
{
	/// <summary>
	/// Reduce range needed to cast the sepll
	/// </summary>
	[SpellHandler(eSpellType.Silence)]
	public class SilenceSpellHandler : SpellHandler
	{
		/// <summary>True for a player or player-like bot, which can be silenced.</summary>
		public static bool AppliesPlayerSilence(GameLiving target) => GameLiving.IsPlayerLike(target);

		public override void OnEffectStart(GameSpellEffect effect)
		{
			base.OnEffectStart(effect);

			if (AppliesPlayerSilence(effect.Owner))
			{
				effect.Owner.SilencedTime = effect.Owner.CurrentRegion.Time + CalculateEffectDuration(effect.Owner);
				effect.Owner.StopCurrentSpellcast();
				effect.Owner.StartInterruptTimer(effect.Owner.SpellInterruptDuration, AttackData.eAttackType.Spell, Caster);
			}
		}

		// constructor
		public SilenceSpellHandler(GameLiving caster, Spell spell, SpellLine spellLine) : base(caster, spell, spellLine) {}
	}
}
