using System;
using System.Linq;
using DOL.GS;
using DOL.GS.Styles;

namespace DOL.AI.Brain
{
    public partial class BotBrain
    {
        private long _nextPvpControl;
        private int _pvpControlSpellId;
        private long _pvpControlCastUntil;
        private bool PvpControlInFlight => Body.IsCasting && GameLoop.GameLoopTime<_pvpControlCastUntil &&
            Body.castingComponent?.SpellHandler?.Spell?.ID==_pvpControlSpellId;
        private GameLiving _meleePetControlTarget;
        private long _meleePetControlUntil;
        private int _meleePetControlSwings;
        private long _meleePetControlCooldownUntil;

        /// <summary>
        /// Owner 2026-11-25: a melee stun style on the pet that attacks a healer is allowed too, but only to land the stun: the bot
        /// stops as soon as the pet is held (or after two swings) and goes back to its real fight. It never stays on the pet.
        /// </summary>
        private GameLiving MeleePetToControl()
        {
            long now = GameLoop.GameLoopTime;
            if (_meleePetControlTarget != null)
            {
                GameLiving held = _meleePetControlTarget;
                if (!held.IsAlive || held.ObjectState != GameObject.eObjectState.Active ||
                    held.CurrentRegionID != Body.CurrentRegionID || AutonomousPetTargeting.IsControlled(held) ||
                    !AutonomousPetTargeting.HarassesGroupHealer(held, Body.Group) ||
                    now >= _meleePetControlUntil || _meleePetControlSwings >= 2)
                {
                    FinishMeleePetControl();
                    return null;
                }
                return held;
            }
            if (now < _meleePetControlCooldownUntil || BotBody?.Group == null || BotBody.IsTemporaryGroupHelper ||
                Body.IsCasting || Body.IsIncapacitated || Body.castingComponent?.HasPendingSkillRequests == true)
                return null;
            GameLiving candidate = AutonomousPetTargeting.PetHarassingHealer(BotBody);
            if (candidate == null || AutonomousPetTargeting.IsControlled(candidate) || BotMeleeStylePolicy.StunImmune(candidate) ||
                Body.GetDistanceTo(candidate) > 1_500)
                return null;
            // An explicit order wins: the companion keeps the target it was given, pet or not, instead of a stun-only run.
            if (CompanionEngagementMode.ForcedAssistTarget(Body) != null || CurrentForcedTarget() != null)
                return null;
            if (BotBody.CharacterClass != null && BotPartyRoles.IsHealingClass((eCharacterClass)BotBody.CharacterClass.ID) &&
                AutonomousPetTargeting.AnotherMemberCanControl(BotBody, candidate))
                return null;
            if (!BotMeleeStylePolicy.HasUsableStunStyle(BotBody, candidate))
                return null;
            _meleePetControlTarget = candidate;
            _meleePetControlUntil = now + 6_000;
            _meleePetControlSwings = 0;
            return candidate;
        }

        /// <summary>Starts the stun attempt on a pet (the healer station asks for it when it has no control spell).</summary>
        private bool TryStartMeleePetControl()
        {
            GameLiving pet = MeleePetToControl();
            if (pet == null)
                return false;
            if (Body.TargetObject != pet)
                Body.TargetObject = pet;
            StopWalkingToStation();
            Body.StopMovingOnPath();
            Body.StopMoving();
            Style queued = Body.styleComponent?.NextCombatStyle;
            if (queued == null || !BotMeleeStylePolicy.IsStunStyle(queued))
            {
                Style stun = BotMeleeStylePolicy.SelectStun(BotBody,
                    Body.attackComponent?.attackAction?.LastAttackData, pet);
                if (stun == null)
                {
                    FinishMeleePetControl();
                    return false;
                }
                if (Body.styleComponent != null)
                    Body.styleComponent.NextCombatStyle = stun;
                _meleePetControlSwings++;
            }
            if (Body.attackComponent?.AttackState != true)
                Body.StartAttack(pet);
            return true;
        }

        private void FinishMeleePetControl()
        {
            GameLiving pet = _meleePetControlTarget;
            bool held = AutonomousPetTargeting.IsControlled(pet);
            _meleePetControlTarget = null;
            _meleePetControlSwings = 0;
            _meleePetControlUntil = 0;
            // A stun that landed needs no retry (its immunity is five times its duration); a miss is not worth a second run at
            // the pet, so the bot ignores it for a while and returns to the real fight.
            _meleePetControlCooldownUntil = GameLoop.GameLoopTime + (held ? 3_000 : 10_000);
            if (pet != null && Body.TargetObject == pet)
            {
                Body.StopAttack();
                Body.TargetObject = null;
            }
        }

        private bool TryPvpCrowdControl()
        {
            if (BotBody?.CanCastCrowdControlSpells != true || Body.IsCasting || Body.IsIncapacitated ||
                Body.castingComponent?.HasPendingSkillRequests == true || GameLoop.GameLoopTime < _nextPvpControl) return false;
            _nextPvpControl = GameLoop.GameLoopTime + 2000;

            // Owner 2026-11-25 (rule 2): a pet that attacks a healer of the group is controlled, never attacked. Any member with a control
            // spell or a melee stun style does it; a healer keeps healing when another member can control it.
            GameLiving healerPet = AutonomousPetTargeting.PetHarassingHealer(BotBody);
            if (healerPet != null && BotBody.CharacterClass != null &&
                BotPartyRoles.IsHealingClass((eCharacterClass)BotBody.CharacterClass.ID) &&
                AutonomousPetTargeting.AnotherMemberCanControl(BotBody, healerPet))
                healerPet = null;
            // An explicit player order to a companion wins over the stun-only rule: that pet is attacked, not controlled.
            if (healerPet != null && (CompanionEngagementMode.ForcedAssistTarget(Body) == healerPet ||
                CurrentForcedTarget() == healerPet))
                healerPet = null;

            if (healerPet == null && !AggroList.Keys.Any(BotPvpCrowdControl.PlayerLike) && !BotPvpCrowdControl.PlayerLike(Body.TargetObject as GameLiving) &&
                Body.Group?.GetMembersInTheGroup().Any(m=>m.IsAttacking && BotPvpCrowdControl.PlayerLike(m.TargetObject as GameLiving))!=true) return false;
            if (healerPet != null && TryControl(healerPet)) return true;
            // PvE never enters this policy; native levels, specs, mana, immunity,
            // interruption and spell timers still decide whether a cast succeeds.
            // Pets are ignored here too (rule 1): only a pet on a healer is a control target.
            GameLiving[] enemies = Body.GetNPCsInRadius(1800).Where(BotPvpCrowdControl.PlayerLike).Cast<GameLiving>()
                .Concat(Body.GetPlayersInRadius(1800)).Where(t => BotSiegeRuntime.LegalEnemy(Body,t) && !t.IsMezzed &&
                    AutonomousFairplay.MayAttack(Body, t) && !AutonomousPetTargeting.IsPlayerPet(t) &&
                    !t.IsStealthed && !BotPvpCrowdControl.Protected(Body,t) && CompanionEngagementMode.Allows(Body,t) &&
                    !CompanionPvpEngagement.Focused(Body,t) && !CompanionPvpEngagement.Defending(Body,t))
                .OrderBy(Body.GetDistanceTo).Take(24).ToArray();
            if (enemies.Length == 0) return false;
            foreach (Spell spell in BotBody.CrowdControlSpells.OrderByDescending(s=>s.SpellType==eSpellType.Mesmerize).ThenByDescending(s=>s.Radius).ThenByDescending(s=>s.Level))
            {
                if (spell.Level>Body.Level || Body.GetSkillDisabledDuration(spell)>0 || Body.Mana<BotBody.PowerCost(spell) ||
                    spell.CastTime>0 && Body.IsBeingInterrupted && !spell.Uninterruptible && !RvrQuickCastsControl(spell)) continue;
                int range = spell.Target==eSpellTarget.SELF || spell.Range<=0 ? spell.Radius : spell.CalculateEffectiveRange(Body);
                GameLiving candidate=enemies.Where(t=>Body.IsWithinRadius(t,range) && !LivingHasEffect(t,spell) &&
                    NeedsOffensiveSpellApplication(t,spell)).OrderByDescending(t=>enemies.Count(n=>n.IsWithinRadius(t,Math.Max(1,spell.Radius))))
                    .ThenBy(Body.GetDistanceTo).FirstOrDefault(t=>BotSiegeRuntime.Visible(Body,t));
                if (candidate==null) continue;
                if (TryControlWith(spell, candidate)) return true;
            }

            bool TryControl(GameLiving target)
            {
                foreach (Spell spell in BotBody.CrowdControlSpells.OrderByDescending(s=>s.SpellType==eSpellType.Mesmerize).ThenByDescending(s=>s.Radius).ThenByDescending(s=>s.Level))
                {
                    if (spell.Level>Body.Level || Body.GetSkillDisabledDuration(spell)>0 || Body.Mana<BotBody.PowerCost(spell) ||
                        spell.CastTime>0 && Body.IsBeingInterrupted && !spell.Uninterruptible && !RvrQuickCastsControl(spell)) continue;
                    int range = spell.Target==eSpellTarget.SELF || spell.Range<=0 ? spell.Radius : spell.CalculateEffectiveRange(Body);
                    if (!Body.IsWithinRadius(target,range) || LivingHasEffect(target,spell) || !NeedsOffensiveSpellApplication(target,spell) ||
                        !BotSiegeRuntime.Visible(Body,target)) continue;
                    if (TryControlWith(spell, target)) return true;
                }
                return false;
            }

            bool TryControlWith(Spell spell, GameLiving target)
            {
                GameObject previous=Body.TargetObject;
                Body.TargetObject=target;
                if (spell.CastTime>0) { Body.StopMovingOnPath(); Body.StopMoving(); }
                // Owner 2026-12-18: interrupted, the control spell goes off with Quickcast in RvR (RvR fight module, RvrQuickCast).
                bool started = spell.CastTime>0 && Body.IsBeingInterrupted && !spell.Uninterruptible
                    ? CastRvrQuickControl(spell, () => CheckOffensiveSpells(spell))
                    : CheckOffensiveSpells(spell);
                if (!started) { Body.TargetObject=previous; return false; }
                _pvpControlSpellId=spell.ID; _pvpControlCastUntil=GameLoop.GameLoopTime+spell.CastTime+2000;
                return true;
            }
            return false;
        }
    }
}
