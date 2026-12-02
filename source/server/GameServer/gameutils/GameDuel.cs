using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using DOL.Language;

namespace DOL.GS
{
    public class GameDuel
    {
        private const string DUEL_PREVIOUS_LASTATTACKTICKPVP = "DUEL_PREVIOUS_LASTATTACKTICKPVP";
        private const string DUEL_PREVIOUS_LASTATTACKEDBYENEMYTICKPVP = "DUEL_PREVIOUS_LASTATTACKEDBYENEMYTICKPVP";

        public GameLiving Starter { get; }
        public GameLiving Target { get; }

        private bool _stopped;

        public GameDuel(GameLiving starter, GameLiving target)
        {
            Starter = starter;
            Target = target;
        }

        /// <summary>Owner 2026-12-02: a duel has two sides. A controlled pet fights for the
        /// living that controls it, but the walk stops at a GameBot: a companion is itself a
        /// duel participant and must not be resolved to its human owner, otherwise its pet
        /// would look like the owner's pet and could not attack the owner in a duel.</summary>
        public static GameLiving SideOf(GameLiving living)
        {
            for (int depth = 0; depth < 8 && living is GameNPC npc && npc is not GameBot &&
                 npc.Brain is IControlledBrain brain; depth++)
            {
                GameLiving owner = brain.Owner;

                if (owner == null)
                    break;

                living = owner;
            }

            return living;
        }

        /// <summary>True when the two actors are the two sides of the same duel, in either direction.
        /// Used by the server rules so a player and a bot may hit each other despite the same realm,
        /// and so their pets fight for their own side.</summary>
        public static bool AreDuelPartners(GameLiving first, GameLiving second)
        {
            GameLiving firstSide = SideOf(first);
            GameLiving secondSide = SideOf(second);

            return firstSide is IGamePlayer a && a.DuelPartner == secondSide ||
                   secondSide is IGamePlayer b && b.DuelPartner == firstSide;
        }

        /// <summary>The other participant, also when <paramref name="living"/> is a controlled pet.</summary>
        public GameLiving GetPartnerOf(GameLiving living)
        {
            living = SideOf(living);
            return living == Starter ? Target : Starter;
        }

        public void Start()
        {
            HandlePlayer(Starter, this);
            HandlePlayer(Target, this);

            static void HandlePlayer(GameLiving living, GameDuel duel)
            {
                // Save before OnDuelStart: a bot starts its attack there and would otherwise
                // store the first duel tick as the value to restore when the duel ends.
                living.TempProperties.SetProperty(DUEL_PREVIOUS_LASTATTACKTICKPVP, living.LastAttackTickPvP);
                living.TempProperties.SetProperty(DUEL_PREVIOUS_LASTATTACKEDBYENEMYTICKPVP, living.LastAttackedByEnemyTickPvP);

                if (living is IGamePlayer player)
                    player.OnDuelStart(duel);
            }
        }

        public void Stop()
        {
            if (_stopped)
                return;

            _stopped = true;

            HandlePlayer(Starter, Target);
            HandlePlayer(Target, Starter);

            static void HandlePlayer(GameLiving living, GameLiving partner)
            {
                if (living is IGamePlayer player)
                    player.OnDuelStop();

                DisengageDuelPet(living, partner);

                living.LastAttackTickPvP = living.TempProperties.GetProperty<long>(DUEL_PREVIOUS_LASTATTACKTICKPVP);
                living.LastAttackedByEnemyTickPvP = living.TempProperties.GetProperty<long>(DUEL_PREVIOUS_LASTATTACKEDBYENEMYTICKPVP);

                lock (living.XpGainersLock)
                {
                    living.XPGainers.Clear();
                }

                if (living is IGamePlayer player)
                {
                    string language = player.Client?.Account?.Language ?? "EN";
                    player.Out.SendMessage(LanguageMgr.GetTranslation(language, "GamePlayer.DuelStop.DuelEnds"), eChatType.CT_Emote, eChatLoc.CL_SystemWindow);
                }

                StopEffects(living, partner);
            }

            static void DisengageDuelPet(GameLiving living, GameLiving partner)
            {
                IControlledBrain controlled = living.ControlledBrain;

                if (controlled?.Body == null)
                    return;

                bool fightingPartner = controlled.Body.TargetObject == partner ||
                    controlled is ControlledMobBrain mob && mob.OrderedAttackTarget == partner;

                if (fightingPartner)
                    DisengageTree(controlled);
            }

            static void DisengageTree(IControlledBrain controlled, int depth = 0)
            {
                if (controlled?.Body == null || depth > 4)
                    return;

                controlled.Disengage();

                if (controlled.Body.ControlledNpcList == null)
                    return;

                foreach (IControlledBrain minion in controlled.Body.ControlledNpcList)
                    DisengageTree(minion, depth + 1);
            }

            static void StopEffects(GameLiving living, GameLiving caster)
            {
                Loop(living.effectListComponent.GetEffects(), caster);

                IControlledBrain controlledBrain = living.ControlledBrain;

                if (controlledBrain != null)
                    Loop(controlledBrain.Body.effectListComponent.GetEffects(), caster);

                static void Loop(List<ECSGameEffect> effects, GameLiving caster)
                {
                    GameNPC petCaster = caster.ControlledBrain?.Body;

                    foreach (ECSGameEffect effect in effects)
                    {
                        if (effect.HasPositiveEffect)
                            continue;

                        ISpellHandler spellHandler = effect.SpellHandler;

                        if (spellHandler == null)
                            continue;

                        if (spellHandler.Caster == caster || (spellHandler.Caster != null && spellHandler.Caster == petCaster))
                        {
                            effect.TriggersImmunity = false;
                            effect.End();
                        }
                    }
                }
            }
        }
    }
}
