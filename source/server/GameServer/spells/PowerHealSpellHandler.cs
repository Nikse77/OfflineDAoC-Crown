using System;
using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
	/// <summary>
	///
	/// </summary>
	[SpellHandler(eSpellType.PowerHeal)]
	public class PowerHealSpellHandler : SpellHandler
	{
		// constructor
		public PowerHealSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

		/// <summary>True for a player or player-like bot whose class cannot receive power heals.</summary>
		public static bool PowerHealHasNoEffect(GameLiving target) =>
			target switch
			{
				GamePlayer player => PowerHealHasNoEffect(player.CharacterClass),
				IGamePlayer bot => PowerHealHasNoEffect(bot.CharacterClass),
				_ => false,
			};

		private static bool PowerHealHasNoEffect(ICharacterClass characterClass) =>
			characterClass is PlayerClass.ClassVampiir or
				PlayerClass.ClassMaulerAlb or
				PlayerClass.ClassMaulerHib or
				PlayerClass.ClassMaulerMid;

		/// <summary>True for a player or player-like bot, whose percentage power heal uses its own pool.</summary>
		public static bool UsesCasterPowerHealAmount(GameLiving caster) => GameLiving.IsPlayerLike(caster);

		/// <summary>Power restored by a fixed or percentage power heal.</summary>
		public static int PowerHealAmount(double spellValue, int maxMana)
		{
			if (spellValue >= 0)
				return (int) Math.Round(spellValue);

			return (int) Math.Round((spellValue * -0.01) * maxMana);
		}

		/// <summary>
		/// Execute heal spell
		/// </summary>
		/// <param name="target"></param>
		public override bool StartSpell(GameLiving target)
		{
			var targets = SelectTargets(target);
			if (targets.Count <= 0) return false;

			bool healed = false;
			int casterSpellValue = PowerHealAmount(Spell.Value, m_caster.MaxMana);

			foreach (GameLiving healTarget in targets)
			{
				if (PowerHealHasNoEffect(healTarget))
					continue;

				int spellValue = UsesCasterPowerHealAmount(m_caster)
					? casterSpellValue
					: PowerHealAmount(Spell.Value, healTarget.MaxMana);

				healed |= HealTarget(healTarget, spellValue);
			}

			// group heals seem to use full power even if no heals
			if (!healed && Spell.Target == eSpellTarget.REALM)
				m_caster.Mana -= PowerCost(target) >> 1; // only 1/2 power if no heal
			else
				m_caster.Mana -= PowerCost(target);

			// send animation for non pulsing spells only
			if (Spell.Pulse == 0)
			{
				if (healed)
				{
					// send animation on all targets if healed
					foreach (GameLiving healTarget in targets)
						SendEffectAnimation(healTarget, 0, false, 1);
				}
				else
				{
					// show resisted effect if not healed
					SendEffectAnimation(Caster, 0, false, 0);
				}
			}

			if (!healed && Spell.CastTime == 0) m_startReuseTimer = false;

			return true;
		}

		/// <summary>
		/// Heals hit points of one target and sends needed messages, no spell effects
		/// </summary>
		/// <param name="target"></param>
		/// <param name="amount">amount of hit points to heal</param>
		/// <returns>true if heal was done</returns>
		public virtual bool HealTarget(GameLiving target, int amount)
		{
			if (target == null || target.ObjectState != GameLiving.eObjectState.Active) return false;

			// we can't heal people we can attack
			if (GameServer.ServerRules.IsAllowedToAttack(Caster, target, true))
				return false;

			if (!target.IsAlive)
			{
				//"You cannot heal the dead!" sshot550.tga
				MessageToCaster(target.GetName(0, true) + " is dead!", eChatType.CT_SpellResisted);
				return false;
			}

			int heal = target.ChangeMana(Caster, eManaChangeType.Spell, amount);

			if (heal == 0)
			{
				if (Spell.Pulse == 0)
				{
					if (target == m_caster) MessageToCaster("Your power is full.", eChatType.CT_SpellResisted);
					else MessageToCaster(target.GetName(0, true) + " power is full.", eChatType.CT_SpellResisted);
				}
				return false;
			}

			if (m_caster == target)
			{
				MessageToCaster("You restore " + heal + " power points.", eChatType.CT_Spell);
				if (heal < amount)
					MessageToCaster("Your power is full.", eChatType.CT_Spell);
			}
			else
			{
				MessageToCaster("You restore " + target.GetName(0, false) + " for " + heal + " power points!", eChatType.CT_Spell);
				MessageToLiving(target, "Your power was restored by " + m_caster.GetName(0, false) + " for " + heal + " points.", eChatType.CT_Spell);
				if (heal < amount)
					MessageToCaster(target.GetName(0, true) + " mana is full.", eChatType.CT_Spell);
			}
			return true;
		}
	}
}
