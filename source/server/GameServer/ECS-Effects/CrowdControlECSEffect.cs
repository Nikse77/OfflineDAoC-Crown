using System.Linq;
using System.Reflection;
using DOL.AI;
using DOL.AI.Brain;
using DOL.GS.Effects;
using DOL.Logging;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;

namespace DOL.GS
{
    public abstract class AbstractCrowdControlECSEffect : ECSGameSpellEffect
    {
        public AbstractCrowdControlECSEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            ImmunityDuration = Properties.IMMUNITY_TIMER_FLAT_LENGTH * 1000; // *1000 to convert to gameloop time
        }

        protected void OnHardCCStart()
        {
            Owner.attackComponent.StopAttack();
            Owner.StopCurrentSpellcast();
            Owner.DisableTurning(true);

            if (Owner is GameNPC npc)
                npc.StopMoving();

            if (Owner.effectListComponent.GetEffects().FirstOrDefault(x => x.GetType() == typeof(SpeedOfSoundECSEffect)) == null)
                UpdatePlayerStatus();
        }

        protected void OnHardCCStop()
        {
            Owner.DisableTurning(false);
            UpdatePlayerStatus();

            // Re-schedule the next think so that the NPC can resume its attack immediately for example.
            if (Owner is GameNPC npc && npc.Brain is ABrain brain)
                brain.NextThinkTick = GameLoop.GameLoopTime;

            if (SpellHandler.Caster.Realm == 0 || Owner.Realm == 0)
                Owner.LastAttackedByEnemyTickPvE = GameLoop.GameLoopTime;
            else
                Owner.LastAttackedByEnemyTickPvP = GameLoop.GameLoopTime;
        }

        protected void UpdatePlayerStatus()
        {
            if (OwnerPlayer != null)
            {
                OwnerPlayer.Client.Out.SendUpdateMaxSpeed();
                if (OwnerPlayer.Group != null)
                    OwnerPlayer.Group.UpdateMember(OwnerPlayer, false, false);
            }
        }

        protected void SendMessages()
        {
            ((SpellHandler)SpellHandler).MessageToLiving(Owner, SpellHandler.Spell.Message1, eChatType.CT_Spell);
            ((SpellHandler)SpellHandler).MessageToCaster(Util.MakeSentence(SpellHandler.Spell.Message2, Owner.GetName(0, true)), eChatType.CT_Spell);
            Message.SystemToArea(Owner, Util.MakeSentence(SpellHandler.Spell.Message2, Owner.GetName(0, true)), eChatType.CT_Spell, Owner, SpellHandler.Caster);
        }
    }

    /// <summary>
    /// Stun Effect
    /// </summary>
    public class StunECSGameEffect : AbstractCrowdControlECSEffect
    {
        private const int StyleAndPetImmunityMultiplier = 5;

        public StunECSGameEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            // Owner 2026-11-12: every stun gives the stun immunity, a summoned pet's too (it used to give none, so a Theurgist's air
            // pet could stun the same target again and again).
            TriggersImmunity = true;

            // Live DAoC (patch 1.72a): a melee style stun and a pet's stun give an immunity five times the stun's duration. Casted
            // stuns keep the flat window.
            if (GrantsDurationBasedImmunity(SpellHandler))
                ImmunityDuration = (int) (Duration * StyleAndPetImmunityMultiplier);
        }

        private static bool GrantsDurationBasedImmunity(ISpellHandler spellHandler)
        {
            if (spellHandler?.Spell is null)
                return false;

            if (spellHandler.Spell.SpellType is eSpellType.StyleStun)
                return true;

            // A controlled pet is a GameNPC with a controlled brain. A gamebot is not a pet, even though BotBrain implements
            // IControlledBrain.
            return spellHandler.Caster is GameNPC { Brain: IControlledBrain } npc && npc is not GameBot;
        }

        public override void OnStartEffect()
        {
            Owner.IsStunned = true;
            OnHardCCStart();
            UpdatePlayerStatus();

            // Immediately start the immunity effect for NPCs. This is used for diminishing returns.
            if (AppliedImmunityType is ImmunityType.Npc && !Owner.effectListComponent.ContainsEffectForEffectType(eEffect.NPCStunImmunity))
                ECSGameEffectFactory.Create(new(Owner, ImmunityDuration, Effectiveness, SpellHandler), static (in i) => new NpcStunImmunityEffect(i));

            // "You are stunned!"
            // "{0} is stunned!"
            OnEffectStartsMsg(true, true, true);
        }

        public override void OnStopEffect()
        {
            Owner.IsStunned = false;
            OnHardCCStop();
            UpdatePlayerStatus();

            // "You recover from the stun.."
            // "{0} recovers from the stun."
            OnEffectExpiresMsg(true, false, true);
        }
    }

    /// <summary>
    /// Mesmerize Effect
    /// </summary>
    public class MezECSGameEffect : AbstractCrowdControlECSEffect
    {
        /// <summary>
        /// Owner 2026-11-20: the client plays the target effect of a mesmerize (the Z's over the head, <c>speffects.csv</c> Duration) for
        /// 10,000 ms only, whatever the spell lasts (up to 80 s), and the server sends it once. It is sent again a little before it
        /// ends, exactly as the first send (with the sound: the owner saw nothing from the repeat sent without it, 2026-11-20), for as
        /// long as the mesmerize lasts. Not seen in the game yet: the interval is a guess.
        /// </summary>
        public const int AnimationRepeatMilliseconds = 10_100;

        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public MezECSGameEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            TriggersImmunity = true;
            PulseFreq = AnimationRepeatMilliseconds;
            NextTick = StartTick + PulseFreq;
        }

        public override void OnEffectPulse()
        {
            ushort clientEffect = SpellHandler.Spell.ClientEffect;

            if (clientEffect == 0)
                return;

            int sent = 0;

            foreach (GamePlayer player in Owner.GetPlayersInRadius(WorldMgr.ClientVisibilityDistance))
            {
                player.Out.SendSpellEffectAnimation(SpellHandler.Caster, Owner, clientEffect, 0, false, 1);
                sent++;
            }

            // Diagnostics for the in-game check of the repeat (a log line per repeat that a real player received).
            if (sent > 0 && log.IsInfoEnabled)
                log.Info($"MEZ_ANIMATION_REPEAT target={Owner.Name} effect={clientEffect} players={sent} elapsedMs={GameLoop.GameLoopTime - StartTick}");
        }

        public override void OnStartEffect()
        {
            Owner.IsMezzed = true;
            OnHardCCStart();
            UpdatePlayerStatus();

            // Immediately start the immunity effect for NPCs. This is used for diminishing returns.
            if (AppliedImmunityType is ImmunityType.Npc && !Owner.effectListComponent.ContainsEffectForEffectType(eEffect.NPCMezImmunity))
                ECSGameEffectFactory.Create(new(Owner, ImmunityDuration, Effectiveness, SpellHandler), static (in i) => new NpcMezImmunityEffect(i));

            // "You are entranced!"
            // "You are mesmerized!"
            OnEffectStartsMsg(true, true, true);
        }

        public override void OnStopEffect()
        {
            Owner.IsMezzed = false;
            OnHardCCStop();
            UpdatePlayerStatus();

            // "You are no longer entranced."
            // "You recover from the mesmerize."
            OnEffectExpiresMsg(true, false, true);
        }
    }
}
