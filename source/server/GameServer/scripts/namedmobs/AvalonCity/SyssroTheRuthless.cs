using System;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
	public class SyssroRuthless : GameEpicBoss
	{
		public SyssroRuthless() : base() { }

		[ScriptLoadedEvent]
		public static void ScriptLoaded(DOLEvent e, object sender, EventArgs args)
		{
			if (log.IsInfoEnabled)
				log.Info("Sys'sro the Ruthless Initializing...");
		}
		public override int GetResist(eDamageType damageType)
		{
			switch (damageType)
			{
				case eDamageType.Slash: return 20; // dmg reduction for melee dmg
				case eDamageType.Crush: return 20; // dmg reduction for melee dmg
				case eDamageType.Thrust: return 20; // dmg reduction for melee dmg
				default: return 30; // dmg reduction for rest resists
			}
		}
		public override double GetArmorAF(eArmorSlot slot)
		{
			return 350;
		}
		public override double GetArmorAbsorb(eArmorSlot slot)
		{
			// 85% ABS is cap.
			return 0.20;
		}
		public override int MaxHealth
		{
			get { return 30000; }
		}

		public override int MeleeAttackRange => 350;
		public override bool HasAbility(string keyName)
		{
			if (IsAlive && keyName == GS.Abilities.CCImmunity)
				return true;
			return base.HasAbility(keyName);
		}
        public override void Die(GameObject killer)
        {
			foreach(GameNPC npc in WorldMgr.GetNPCsFromRegion(CurrentRegionID))
            {
				if(npc != null)
                {
					if(npc.IsAlive && npc.Brain is PitMonsterBrain)
                    {
						npc.Die(npc);
                    }
                }
            }
            base.Die(killer);
        }
        public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60166729);
			LoadTemplate(npcTemplate);
			RespawnInterval = ServerProperties.Properties.SET_EPIC_GAME_ENCOUNTER_RESPAWNINTERVAL * 60000;//1min is 60000 miliseconds
			Faction = FactionMgr.GetFactionByID(11);
			CreateMonsters = false;
			if(CreateMonsters==false)
            {
				CreatePitMonsters();
				CreateMonsters = true;
            }
			SyssroRuthlessBrain sbrain = new SyssroRuthlessBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = false;//load from database
			SaveIntoDatabase();
			base.AddToWorld();
			return true;
		}
		public static bool CreateMonsters = false;
		public void CreatePitMonsters()
        {
			if (PitMonster.PitMonsterCount == 0)
			{
                #region Pit Monster location
                PitMonster Add = new PitMonster();
				Add.X = 41375;
				Add.Y = 40134;
				Add.Z = 7726;
				Add.CurrentRegion = CurrentRegion;
				Add.Heading = 2600;
				Add.AddToWorld();

				PitMonster Add2 = new PitMonster();
				Add2.X = 41484;
				Add2.Y = 40198;
				Add2.Z = 7725;
				Add2.CurrentRegion = CurrentRegion;
				Add2.Heading = 1818;
				Add2.AddToWorld();

				PitMonster Add3 = new PitMonster();
				Add3.X = 41695;
				Add3.Y = 40142;
				Add3.Z = 7730;
				Add3.CurrentRegion = CurrentRegion;
				Add3.Heading = 1287;
				Add3.AddToWorld();

				PitMonster Add4 = new PitMonster();
				Add4.X = 41916;
				Add4.Y = 40469;
				Add4.Z = 7724;
				Add4.CurrentRegion = CurrentRegion;
				Add4.Heading = 347;
				Add4.AddToWorld();

				PitMonster Add5 = new PitMonster();
				Add5.X = 41995;
				Add5.Y = 40874;
				Add5.Z = 7726;
				Add5.CurrentRegion = CurrentRegion;
				Add5.Heading = 2754;
				Add5.AddToWorld();

				PitMonster Add6 = new PitMonster();
				Add6.X = 41780;
				Add6.Y = 41185;
				Add6.Z = 7727;
				Add6.CurrentRegion = CurrentRegion;
				Add6.Heading = 48;
				Add6.AddToWorld();

				PitMonster Add7 = new PitMonster();
				Add7.X = 41488;
				Add7.Y = 41402;
				Add7.Z = 7736;
				Add7.CurrentRegion = CurrentRegion;
				Add7.Heading = 1438;
				Add7.AddToWorld();

				PitMonster Add8 = new PitMonster();
				Add8.X = 41261;
				Add8.Y = 41246;
				Add8.Z = 7728;
				Add8.CurrentRegion = CurrentRegion;
				Add8.Heading = 3480;
				Add8.AddToWorld();

				PitMonster Add9 = new PitMonster();
				Add9.X = 41001;
				Add9.Y = 40966;
				Add9.Z = 7727;
				Add9.CurrentRegion = CurrentRegion;
				Add9.Heading = 2868;
				Add9.AddToWorld();

				PitMonster Add10 = new PitMonster();
				Add10.X = 40978;
				Add10.Y = 40538;
				Add10.Z = 7727;
				Add10.CurrentRegion = CurrentRegion;
				Add10.Heading = 3357;
				Add10.AddToWorld();

				PitMonster Add11 = new PitMonster();
				Add11.X = 41335;
				Add11.Y = 40736;
				Add11.Z = 7707;
				Add11.CurrentRegion = CurrentRegion;
				Add11.Heading = 2775;
				Add11.AddToWorld();

				PitMonster Add12 = new PitMonster();
				Add12.X = 41712;
				Add12.Y = 40832;
				Add12.Z = 7712;
				Add12.CurrentRegion = CurrentRegion;
				Add12.Heading = 1342;
				Add12.AddToWorld();

				PitMonster Add13 = new PitMonster();
				Add13.X = 41564;
				Add13.Y = 40489;
				Add13.Z = 7711;
				Add13.CurrentRegion = CurrentRegion;
				Add13.Heading = 107;
				Add13.AddToWorld();

				PitMonster Add14 = new PitMonster();
				Add14.X = 41481;
				Add14.Y = 41083;
				Add14.Z = 7719;
				Add14.CurrentRegion = CurrentRegion;
				Add14.Heading = 1829;
				Add14.AddToWorld();

				PitMonster Add15 = new PitMonster();
				Add15.X = 41490;
				Add15.Y = 40758;
				Add15.Z = 7701;
				Add15.CurrentRegion = CurrentRegion;
				Add15.Heading = 1979;
				Add15.AddToWorld();
				#endregion
			}
        }
	}
}
namespace DOL.AI.Brain
{
	public class SyssroRuthlessBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public SyssroRuthlessBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 400;
			ThinkInterval = 1500;
		}
		/// <summary>Where a thrown victim lands: the middle of the pit.</summary>
		public const int PitX = 41489, PitY = 40699, PitZ = 8145;
		public const ushort PitHeading = 2096;
		/// <summary>The throw picks among the victims within this of the boss.</summary>
		public const ushort ThrowRadius = 2500;

		// Owner 2026-12-19 ("rgioniamo sullo script del boss che mi sembra sbagliato"): the throw state was static and the victim
		// list was never emptied, so a player once near the boss could be thrown from anywhere, even from another region, and a
		// throw with nobody to throw never armed the next. Now per boss, the victims are looked up at each throw and the next
		// throw is armed whatever happened.
		private bool _throwArmed;
		private bool _pulled;

		private int ThrowVictim(ECSGameTimer timer)
		{
			_throwArmed = false;
			if (!Body.IsAlive || !HasAggro)
				return 0;
			// Owner 2026-12-19 ("i bot vanno equiparati ai player in questi casi"): a live human player or a live gamebot
			// (companion or autonomous) near the boss, not its current target.
			List<GameLiving> victims = NamedMobVictims.InRadius(Body, ThrowRadius)
				.Where(victim => victim != Body.TargetObject)
				.ToList();
			if (victims.Count == 0)
				return 0;
			GameLiving thrown = victims[Util.Random(0, victims.Count - 1)];
			thrown.MoveTo(Body.CurrentRegionID, PitX, PitY, PitZ, PitHeading);
			return 0;
		}
		public override void Think()
		{
			if (!CheckProximityAggro())
			{
				//set state to RETURN TO SPAWN
				FSM.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);
				Body.Health = Body.MaxHealth;
				_pulled = false;
			}
			if (HasAggro && Body.TargetObject != null)
			{
				if (!_throwArmed)
				{
					new ECSGameTimer(Body, new ECSGameTimer.ECSTimerCallback(ThrowVictim), Util.Random(10000, 15000));//timer to port and pick a victim
					_throwArmed = true;
				}
				if (!_pulled)
				{
					foreach (GameNPC npc in WorldMgr.GetNPCsFromRegion(Body.CurrentRegionID))
					{
						if (npc != null)
						{
							if (npc.IsAlive && npc.PackageID == "SyssroBaf")
							{
								AddAggroListTo(npc.Brain as StandardMobBrain); // add to aggro mobs with IssordenBaf PackageID
							}
						}
					}
					_pulled = true;
				}
			}
			base.Think();
		}
	}
}
//////////////////////////////////////////////////////////////////////Pit snare mobs//////////////////////////////////////
namespace DOL.GS
{
	/// <summary>
	/// Immune to every damage type but Essence: owner 2026-12-19 ("non devono prendere target inutili"), bots leave it alone
	/// (<see cref="IUselessBotTarget"/>).
	/// </summary>
	public class PitMonster : GameNPC, IUselessBotTarget
	{
		public PitMonster() : base() { }
		public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
		{
			if (NamedMobDamage.CountsAsAttacker(source))
			{
				if (damageType == eDamageType.Body || damageType == eDamageType.Cold ||
					damageType == eDamageType.Energy || damageType == eDamageType.Heat
					|| damageType == eDamageType.Matter || damageType == eDamageType.Spirit ||
					damageType == eDamageType.Crush || damageType == eDamageType.Thrust
					|| damageType == eDamageType.Slash)
				{
					GamePlayer truc;
					if (source is GamePlayer)
						truc = (source as GamePlayer);
					else
						truc = (source as GameSummonedPet)?.Owner as GamePlayer;
					if (truc != null)
						truc.Out.SendMessage(Name + " is immune to any damage!", eChatType.CT_System,
							eChatLoc.CL_ChatWindow);
					base.TakeDamage(source, damageType, 0, 0);
					return;
				}
				else
				{
					base.TakeDamage(source, damageType, damageAmount, criticalAmount);
				}
			}
		}
		public override double GetArmorAF(eArmorSlot slot)
		{
			return 1000;
		}
		public override double GetArmorAbsorb(eArmorSlot slot)
		{
			// 85% ABS is cap.
			return 0.85;
		}
		public override int MaxHealth
		{
			get { return 5000; }
		}
		public override void OnAttackEnemy(AttackData ad) //on enemy actions
		{
			if (ad != null && (ad.AttackResult == eAttackResult.HitUnstyled || ad.AttackResult == eAttackResult.HitStyle))
			{
				CastSpell(Snare, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
			}
			base.OnAttackEnemy(ad);
		}
		public static int PitMonsterCount = 0;
        public override void Die(GameObject killer)
        {
			--PitMonsterCount;
            base.Die(killer);
        }
        public override bool AddToWorld()
		{
			Model = 823;
			Name = "Sys'sro's Pit Monster";
			Size = 37;
			Level = (byte)Util.Random(60, 65);
			Strength = 80;
			Dexterity = 200;
			Constitution = 100;
			Quickness = 130;
			MaxSpeedBase = 0;
			++PitMonsterCount;
			Faction = FactionMgr.GetFactionByID(11);
			RespawnInterval = -1;
			PitMonsterBrain sbrain = new PitMonsterBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = true;
			base.AddToWorld();
			return true;
		}
		private Spell m_Snare;

		private Spell Snare
		{
			get
			{
				if (m_Snare == null)
				{
					DbSpell spell = new DbSpell();
					spell.AllowAdd = false;
					spell.CastTime = 0;
					spell.RecastDelay = 2;
					spell.ClientEffect = 2135;
					spell.Icon = 2135;
					spell.TooltipId = 2135;
					spell.Name = "Beast Snare";
					spell.Value = 60;
					spell.Duration = 30;
					spell.Range = 350;
					spell.SpellID = 11801;
					spell.Target = eSpellTarget.ENEMY.ToString();
					spell.Type = eSpellType.StyleSpeedDecrease.ToString();
					spell.Uninterruptible = true;
					spell.MoveCast = true;
					spell.DamageType = (int)eDamageType.Body;
					m_Snare = new Spell(spell, 70);
				}
				return m_Snare;
			}
		}
	}
}
namespace DOL.AI.Brain
{
	public class PitMonsterBrain : StandardMobBrain
	{
		public PitMonsterBrain()
			: base()
		{
			AggroLevel = 100;
			AggroRange = 0;
			ThinkInterval = 1500;
		}
		public override void Think()
		{
			// Owner 2026-12-19 ("i bot vanno equiparati ai player in questi casi"): bots in reach are fought like players. The dead
			// leave the aggro list by the ordinary rules; one death no longer wipes the whole list.
			foreach (GameLiving victim in NamedMobVictims.InRadius(Body, (ushort)Body.attackComponent.AttackRange))
			{
				if (!AggroList.ContainsKey(victim))
					AddToAggroList(victim, 200);
			}
			base.Think();
		}
	}
}
