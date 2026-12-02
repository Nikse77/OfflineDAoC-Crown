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

        /// <summary>Owner 2026-12-02: real players do not implement IGamePlayer (only GameBot
        /// does), so duel code must look at both types explicitly.</summary>
        public static GameLiving DuelPartnerOf(GameLiving living) => living switch
        {
            GamePlayer player => player.DuelPartner,
            IGamePlayer bot => bot.DuelPartner,
            _ => null
        };

        /// <summary>True when the two actors are the two sides of the same duel, in either direction.
        /// Used by the server rules so a player and a bot may hit each other despite the same realm,
        /// and so their pets fight for their own side.</summary>
        public static bool AreDuelPartners(GameLiving first, GameLiving second)
        {
            // This runs at the top of every server-rule attack check, so it must be
            // inert when either actor is missing or neither side has a duel.
            if (first == null || second == null)
                return false;

            GameLiving firstSide = SideOf(first);
            GameLiving secondSide = SideOf(second);
            GameLiving firstPartner = DuelPartnerOf(firstSide);
            GameLiving secondPartner = DuelPartnerOf(secondSide);

            return firstPartner != null && firstPartner == secondSide ||
                   secondPartner != null && secondPartner == firstSide;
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

                if (living is GamePlayer gamePlayer)
                    gamePlayer.OnDuelStart(duel);
                else if (living is IGamePlayer botPlayer)
                    botPlayer.OnDuelStart(duel);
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
                if (living is GamePlayer gamePlayer)
                    gamePlayer.OnDuelStop();
                else if (living is IGamePlayer botPlayer)
                    botPlayer.OnDuelStop();

                DisengageDuelPets(living);

                living.LastAttackTickPvP = living.TempProperties.GetProperty<long>(DUEL_PREVIOUS_LASTATTACKTICKPVP);
                living.LastAttackedByEnemyTickPvP = living.TempProperties.GetProperty<long>(DUEL_PREVIOUS_LASTATTACKEDBYENEMYTICKPVP);

                lock (living.XpGainersLock)
                {
                    living.XPGainers.Clear();
                }

                SendDuelEndMessage(living);

                StopEffects(living, partner);
            }

            static void DisengageDuelPets(GameLiving living)
            {
                IControlledBrain controlled = living.ControlledBrain;

                if (controlled?.Body == null)
                    return;

                // Owner 2026-12-02: a pet that took part in the duel must not keep
                // attacking or finish a cast after the duel has ended. Disengage the
                // whole controlled tree, whatever its current target is.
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

            static void SendDuelEndMessage(GameLiving living)
            {
                IPacketLib output;
                string language;

                switch (living)
                {
                    case GamePlayer player:
                        output = player.Out;
                        language = player.Client?.Account?.Language ?? "EN";
                        break;
                    case IGamePlayer bot:
                        output = bot.Out;
                        language = bot.Client?.Account?.Language ?? "EN";
                        break;
                    default:
                        return;
                }

                output?.SendMessage(LanguageMgr.GetTranslation(language, "GamePlayer.DuelStop.DuelEnds"), eChatType.CT_Emote, eChatLoc.CL_SystemWindow);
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
