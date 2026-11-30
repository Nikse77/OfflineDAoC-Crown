using System;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;

namespace DOL.GS.spells
{
	/// <summary>
	/// Power Rend is a style effect unique to the Valkyrie's sword specialization line.
	/// </summary>
	[SpellHandler(eSpellType.PowerRend)]
	public class PowerRendSpellHandler : SpellHandler
	{
		private Random m_rng = new Random();

		public PowerRendSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

		/// <summary>True for a player or player-like bot, which loses mana to Power Rend.</summary>
		public static bool UsesPlayerPowerRend(GameLiving target) => GameLiving.IsPlayerLike(target);

		/// <summary>Power removed by Power Rend, capped by the current mana.</summary>
		public static int PowerRendValue(int maxMana, int currentMana, double spellValue, double variance)
		{
			int value = (int) (maxMana * spellValue * variance);
			return Math.Max(0, Math.Min(value, currentMana));
		}

				
		public override void OnDirectEffect(GameLiving target)
		{
			if (!target.IsAlive || target.ObjectState != GameLiving.eObjectState.Active)
				return;

			SendEffectAnimation(target, m_spell.ClientEffect, boltDuration: 0, noSound: false, success: 1);
						
			/*var mesmerizeEffect = target.FindEffectOnTarget("Mesmerize");
			if (mesmerizeEffect != null)
				mesmerizeEffect.Cancel(false);

			var speedDecreaseEffect = target.FindEffectOnTarget("SpeedDecrease");
			if (speedDecreaseEffect != null)
				speedDecreaseEffect.Cancel(false);*/

						
			bool playerLike = UsesPlayerPowerRend(target);
			var necroPet = target as NecromancerPet;
			
			if (playerLike || necroPet != null)
			{
				int powerRendValue;

				if (playerLike)
				{
					powerRendValue = PowerRendValue(target.MaxMana, target.Mana, Spell.Value, GetVariance());
					target.Mana -= powerRendValue;
					target.MessageToSelf(string.Format(m_spell.Message2, powerRendValue), eChatType.CT_Spell);
				}
				else
				{
					powerRendValue = PowerRendValue(necroPet.Owner.MaxMana, necroPet.Owner.Mana, Spell.Value, GetVariance());
					necroPet.Owner.Mana -= powerRendValue;
					necroPet.Owner.MessageToSelf(string.Format(m_spell.Message2, powerRendValue), eChatType.CT_Spell);
				}

				MessageToCaster(string.Format(m_spell.Message1, powerRendValue), eChatType.CT_Spell);
			}
		}
		
		public override void ApplyEffectOnTarget(GameLiving target)
		{
			if (target == null || target.CurrentRegion == null)
				return;

			base.ApplyEffectOnTarget(target);

			target.StartInterruptTimer(target.SpellInterruptDuration, AttackData.eAttackType.Spell, Caster);
		}

		public override double CalculateSpellResistChance(GameLiving target) => 100 - CalculateToHitChance(target);

		private double GetVariance()
		{
			int intRandom = m_rng.Next(0, 37);
			double factor = 1 + (double)intRandom / 100;
			return factor;
		}
	}
}
