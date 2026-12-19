using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public class MoranTheMighty : GameEpicBoss
    {
        private static new readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public MoranTheMighty()
            : base()
        {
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
            get { return 40000; }
        }
        public override int MeleeAttackRange => 450;
        public override bool HasAbility(string keyName)
        {
            if (IsAlive && keyName == GS.Abilities.CCImmunity)
                return true;

            return base.HasAbility(keyName);
        }
        
        public override bool AddToWorld()
        {
            INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(770024);
            LoadTemplate(npcTemplate);

            // giant
            BodyType = 5;
            Race = 2004;
            Size = 230;

            TetherRange = 4500;

            Faction = FactionMgr.GetFactionByID(31);
            RespawnInterval = ServerProperties.Properties.SET_EPIC_GAME_ENCOUNTER_RESPAWNINTERVAL * 60000;//1min is 60000 miliseconds

            MoranBrain sBrain = new MoranBrain();
            MoranBrain._aggroStart = true;
            SetOwnBrain(sBrain);
            base.AddToWorld();
            return true;
        }
    }
}

namespace DOL.AI.Brain
{
    public class MoranBrain : StandardMobBrain
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static bool _aggroStart = true;
        
        public MoranBrain()
            : base()
        {
            AggroLevel = 100;
            AggroRange = 500;
        }

        public void BroadcastMessage(String message)
        {
            foreach (GamePlayer player in Body.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                player.Out.SendMessage(message, eChatType.CT_Broadcast, eChatLoc.CL_SystemWindow);
            }
        }

        public override void Think()
        {
            if (Body.InCombatInLast(60 * 1000) == false && Body.InCombatInLast(65 * 1000))
            {
                Body.Health = Body.MaxHealth;
                Body.ReturnToSpawnPoint(NpcMovementComponent.DEFAULT_WALK_SPEED);
            }

            if (HasAggro && Body.InCombat)
            {
                if (Body.TargetObject != null)
                {
                    if (_aggroStart)
                    {
                        // Owner 2026-12-19: the camp also turns on bots, and only the camp's own monsters are sent (bots
                        // and pets near him were told to attack players too).
                        var victims = new List<GameLiving>(NamedMobVictims.InRadius(Body, 2250));
                        foreach (GameNPC npc in Body.GetNPCsInRadius(1500))
                        {
                            if (!IsCampMob(npc))
                                continue;
                            foreach (GameLiving victim in victims)
                            {
                                npc.StartAttack(victim);
                            }
                        }

                        _aggroStart = false;
                    }
                    else
                    {
                        // chance to teleport a random player to another mob camp 
                        if (Util.Chance(5) && Body.HealthPercent <= 50)
                        {
                            new ECSGameTimer(Body, new ECSGameTimer.ECSTimerCallback(TeleportPlayerAway), 5000);
                        }
                    }
                }
            }
            else
            {
                _aggroStart = true;
            }

            base.Think();
        }

        private bool IsCampMob(GameNPC npc) => npc != null && npc != Body && npc is not GameBot && npc.Brain is not IControlledBrain && npc.Realm == Body.Realm;

        // Every player and bot within 2,000 units is tossed to one of three camps, as before for players only (owner 2026-12-19).
        public int TeleportPlayerAway(ECSGameTimer timer)
        {
            foreach (GameLiving victim in new List<GameLiving>(NamedMobVictims.InRadius(Body, 2000)))
            {
                string gender = victim.Gender switch
                {
                    eGender.Female => "her",
                    eGender.Male => "him",
                    _ => "it",
                };
                BroadcastMessage(String.Format("{0} picked up {1} on gust of winds and tossed {2} away! ", Body.Name, victim.Name, gender));
                (victim as GamePlayer)?.Out.SendSpellEffectAnimation(victim, victim, 1735, 0, false, 1);
                switch (Util.Random(1, 3))
                {
                    case 1: victim.MoveTo(1, 401943, 753091, 222, 3499); break;
                    case 2: victim.MoveTo(1, 406787, 749150, 213, 3926); break;
                    default: victim.MoveTo(1, 401061, 755882, 469, 3050); break;
                }
                foreach (GameNPC npc in victim.GetNPCsInRadius(2000))
                {
                    if (IsCampMob(npc))
                        npc.StartAttack(victim);
                }
            }
            return 0;
        }

        public override void Notify(DOLEvent e, object sender, EventArgs args)
        {
            base.Notify(e, sender, args);
        }
    }
}
