using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;

namespace DOL.GS
{
    /// <summary>
    /// Runs /buffgroup (owner 2026-12-22): casts the player's own buffs (<see cref="GroupBuffPlan"/>), one at a time and at their normal
    /// cost, on the members of the group that lack them, the player included and pets excluded. The player's selected target never changes:
    /// the spell handler asks <see cref="TargetFor"/> for the member, as the resurrection spells pick theirs.
    /// </summary>
    public class PlayerGroupBuffing
    {
        private const int TimerInterval = 100;
        private const int SpellStartGraceMilliseconds = 1000;

        private readonly GamePlayer _player;
        private readonly Dictionary<eSpellType, (Spell Spell, SpellLine Line)> _spells = new();
        private readonly HashSet<(GameLiving Target, int SpellId)> _attempted = new();
        private readonly HashSet<string> _unreached = new();
        private ECSGameTimer _timer;
        private bool _active;
        private eGroupBuffSet _set;
        private int _castCount;

        // The cast under way. Read and written by the casting service too, through the cast events and TargetFor.
        private volatile Spell _pendingSpell;
        private volatile GameLiving _pendingTarget;
        private volatile bool _pendingSucceeded;
        private bool _pendingSeen;
        private long _pendingRequestedTick;

        public PlayerGroupBuffing(GamePlayer player)
        {
            _player = player;
        }

        /// <summary>The member the buff being cast by /buffgroup is for; null for every other cast.</summary>
        public GameLiving TargetFor(Spell spell)
        {
            Spell pending = _pendingSpell;
            return pending != null && spell != null && pending.ID == spell.ID ? _pendingTarget : null;
        }

        public void Start(eGroupBuffSet set)
        {
            if (_active)
            {
                Send("You are already buffing your group.");
                return;
            }

            if (Blocker() is string reason)
            {
                Send($"You can't buff your group now: {reason}.");
                return;
            }

            if (_player.IsCasting || _player.castingComponent.HasPendingSkillRequests)
            {
                Send("You can't buff your group now: you are already casting.");
                return;
            }

            _set = set;
            FindSpells();

            if (_spells.Count == 0)
            {
                Send($"You have no {SetName}buff to cast on your group.");
                return;
            }

            _player.StyleSequence.StopManualSpell("/buffgroup");
            _attempted.Clear();
            _unreached.Clear();
            _castCount = 0;
            _active = true;
            GameEventMgr.AddHandler(_player, GameLivingEvent.CastFinished, OnCastFinished);

            if (CastNext())
            {
                _timer ??= new ECSGameTimer(_player, OnTimerTick);
                _timer.Start(TimerInterval);
            }
        }

        /// <summary>A spell the player cast by hand.</summary>
        public void StopManualSpell(string spellName) => Stop($"manual spell {spellName}");

        public void StopSilently() => End();

        private void FindSpells()
        {
            _spells.Clear();

            foreach ((Skill skill, Skill related) in _player.GetAllUsableSkills())
                Consider(skill as Spell, related as SpellLine);

            foreach ((SpellLine line, List<Skill> skills) in _player.GetAllUsableListSpells())
            {
                foreach (Skill skill in skills)
                    Consider(skill as Spell, line);
            }

            void Consider(Spell spell, SpellLine line)
            {
                if (line == null || !GroupBuffPlan.IsGroupBuff(spell, _set))
                    return;

                _spells.TryGetValue(spell.SpellType, out (Spell Spell, SpellLine Line) best);

                if (GroupBuffPlan.IsStronger(spell, best.Spell))
                    _spells[spell.SpellType] = (spell, line);
            }
        }

        private int OnTimerTick(ECSGameTimer timer)
        {
            if (!_active)
                return 0;

            if (_player.ObjectState is not GameObject.eObjectState.Active)
            {
                End();
                return 0;
            }

            // A cast that has just ended successfully counts even if the player moves right after it.
            if (_pendingSpell != null && _pendingSucceeded)
            {
                _castCount++;
                _unreached.Remove(_pendingTarget.Name);
                ClearPending();
            }

            if (Blocker() is string reason)
            {
                Stop(reason);
                return 0;
            }

            SpellHandler current = _player.castingComponent.SpellHandler;

            if (_pendingSpell == null)
            {
                if (current == null)
                    return CastNext() ? TimerInterval : 0;

                // The handler of the buff that has just been cast is dropped at the end of its tick.
                if (!current.IsInCastingPhase)
                    return TimerInterval;

                Stop("you are casting another spell");
                return 0;
            }

            if (current != null)
            {
                if (current.Spell.ID != _pendingSpell.ID)
                {
                    Stop("you are casting another spell");
                    return 0;
                }

                _pendingSeen = true;
                return TimerInterval;
            }

            if (!_pendingSeen && GameLoop.GameLoopTime - _pendingRequestedTick <= SpellStartGraceMilliseconds)
                return TimerInterval;

            // The cast ended without success: the member walked away, died or went behind a wall, or the player was interrupted.
            if (CanReach(_pendingTarget, _pendingSpell))
            {
                Stop(_pendingSeen ? "the cast was interrupted" : "the spell did not start");
                return 0;
            }

            if (_pendingTarget.IsAlive)
                _unreached.Add(_pendingTarget.Name);

            ClearPending();
            return CastNext() ? TimerInterval : 0;
        }

        private bool CastNext()
        {
            if (!TryFindNext(out GameLiving target, out Spell spell, out SpellLine line))
            {
                Complete();
                return false;
            }

            if (_player.Concentration < spell.Concentration)
            {
                Stop("you have no concentration left");
                return false;
            }

            if (ScriptMgr.CreateSpellHandler(_player, spell, line) is SpellHandler handler && _player.Mana < handler.PowerCost(target))
            {
                Stop("you don't have enough power");
                return false;
            }

            _attempted.Add((target, spell.ID));
            _pendingSucceeded = false;
            _pendingSeen = false;
            _pendingRequestedTick = GameLoop.GameLoopTime;
            _pendingTarget = target;
            _pendingSpell = spell;

            if (!_player.CastSpell(spell, line))
            {
                Stop("the spell did not start");
                return false;
            }

            Send($"Buffing {(target == _player ? "yourself" : target.Name)}: {spell.Name}.");
            return true;
        }

        private bool TryFindNext(out GameLiving target, out Spell spell, out SpellLine line)
        {
            spell = null;
            line = null;
            List<GameLiving> targets = [_player];
            Group group = _player.Group; // Read once: the group can disband between two reads.

            if (group != null)
                targets.AddRange(group.GetMembersInTheGroup().Where(member => member != _player));

            if (!GroupBuffPlan.TryNext(targets, _player, _spells.Keys, Needs, out target, out eSpellType type))
                return false;

            (spell, line) = _spells[type];
            return true;
        }

        private bool Needs(GameLiving target, eSpellType type)
        {
            Spell spell = _spells[type].Spell;

            if (!target.IsAlive || _attempted.Contains((target, spell.ID)) || BotBuffRules.IsWastedOn(target, spell) ||
                EffectListService.GetEffectOnTarget(target, EffectHelper.GetEffectFromSpell(spell)) != null)
                return false;

            if (CanReach(target, spell))
                return true;

            _unreached.Add(target.Name);
            return false;
        }

        private bool CanReach(GameLiving target, Spell spell) =>
            target == _player ||
            target.IsAlive && target.ObjectState is GameObject.eObjectState.Active &&
            _player.IsWithinRadius(target, spell.CalculateEffectiveRange(_player)) &&
            !CombatLineOfSight.Blocks(_player, target);

        /// <summary>Why the player can't buff now, or null.</summary>
        private string Blocker()
        {
            if (!_player.IsAlive)
                return "you are dead";
            if (_player.InCombat)
                return "you are in combat";
            if (_player.IsMoving)
                return "you are moving";
            if (_player.IsSitting)
                return "you are sitting";
            if (_player.IsCrowdControlled || _player.IsSilenced)
                return "you are unable to cast";
            return null;
        }

        private void OnCastFinished(DOLEvent e, object sender, EventArgs args)
        {
            if (args is CastingEventArgs cast && cast.SpellHandler?.Caster == _player && _pendingSpell is Spell pending &&
                cast.SpellHandler.Spell?.ID == pending.ID)
                _pendingSucceeded = true;
        }

        private void Complete()
        {
            string unreached = Unreached();

            if (_castCount > 0)
                Send($"Group buffs complete: {_castCount} cast.{unreached}");
            else if (unreached.Length > 0)
                Send($"No buff cast.{unreached}");
            else
                Send($"Your group already has all your {SetName}buffs.");

            End();
        }

        private void Stop(string reason)
        {
            if (!_active)
                return;

            Send($"Group buffs stopped: {reason}. {_castCount} cast.{Unreached()} Use /buffgroup{(_set is eGroupBuffSet.All ? string.Empty : $" {SetName.TrimEnd()}")} to continue.");
            End();
        }

        private string SetName => _set switch
        {
            eGroupBuffSet.Base => "base ",
            eGroupBuffSet.Spec => "spec ",
            _ => string.Empty
        };

        private string Unreached() =>
            _unreached.Count == 0 ? string.Empty : $" Too far or out of sight: {string.Join(", ", _unreached)}.";

        private void End()
        {
            if (!_active)
                return;

            _active = false;
            ClearPending();
            _timer?.Stop();
            GameEventMgr.RemoveHandler(_player, GameLivingEvent.CastFinished, OnCastFinished);
        }

        private void ClearPending()
        {
            _pendingSpell = null;
            _pendingTarget = null;
            _pendingSucceeded = false;
        }

        private void Send(string message) => _player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
    }
}
