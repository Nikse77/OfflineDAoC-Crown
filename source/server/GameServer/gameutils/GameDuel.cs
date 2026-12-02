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

        /// <summary>True when the two actors are the two sides of the same duel, in either direction.
        /// Used by the server rules so a player and a bot may hit each other despite the same realm.</summary>
        public static bool AreDuelPartners(GameLiving first, GameLiving second) =>
            first is IGamePlayer a && a.IsDuelPartner(second) ||
            second is IGamePlayer b && b.IsDuelPartner(first);

        /// <summary>The other participant, also when <paramref name="living"/> is a controlled pet.</summary>
        public GameLiving GetPartnerOf(GameLiving living)
        {
            // A GameBot implements IControlledBrain for the native pet surface, but it is a
            // duel participant itself: only real pets resolve to their owner here.
            if (living is GameNPC npc && npc is not GameBot && npc.Brain is IControlledBrain brain)
                living = brain.GetLivingOwner();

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
