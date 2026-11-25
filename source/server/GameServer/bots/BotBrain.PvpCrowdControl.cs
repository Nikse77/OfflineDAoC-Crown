using System;
using System.Linq;
using DOL.GS;

namespace DOL.AI.Brain
{
    public partial class BotBrain
    {
        private long _nextPvpControl;
        private int _pvpControlSpellId;
        private long _pvpControlCastUntil;
        private bool PvpControlInFlight => Body.IsCasting && GameLoop.GameLoopTime<_pvpControlCastUntil &&
            Body.castingComponent?.SpellHandler?.Spell?.ID==_pvpControlSpellId;
        private bool TryPvpCrowdControl()
        {
            if (BotBody?.CanCastCrowdControlSpells != true || Body.IsCasting || Body.IsIncapacitated ||
                Body.castingComponent?.HasPendingSkillRequests == true || GameLoop.GameLoopTime < _nextPvpControl) return false;
            _nextPvpControl = GameLoop.GameLoopTime + 2000;

            // Owner 2026-11-25 (rule 2): a pet that attacks a healer of the group is controlled, never attacked. Any member with a control
            // spell does it; a healer keeps healing when another member can control it.
            GameLiving healerPet = AutonomousPetTargeting.PetHarassingHealer(Body);
            if (healerPet != null && BotBody.CharacterClass != null &&
                BotPartyRoles.IsHealingClass((eCharacterClass)BotBody.CharacterClass.ID) &&
                Body.Group?.GetMembersInTheGroup().Any(m => m != Body && m.IsAlive && m is GameBot other && other.CanCastCrowdControlSpells) == true)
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
                    spell.CastTime>0 && Body.IsBeingInterrupted && !spell.Uninterruptible) continue;
                int range = spell.Target==eSpellTarget.SELF || spell.Range<=0 ? spell.Radius : spell.CalculateEffectiveRange(Body);
                GameLiving candidate=enemies.Where(t=>Body.IsWithinRadius(t,range) && !LivingHasEffect(t,spell) &&
                    NeedsOffensiveSpellApplication(t,spell)).OrderByDescending(t=>enemies.Count(n=>n.IsWithinRadius(t,Math.Max(1,spell.Radius))))
                    .ThenBy(Body.GetDistanceTo).FirstOrDefault(t=>BotSiegeRuntime.Visible(Body,t));
                if (candidate==null) continue;
                if (TryControlWith(spell, candidate)) return true;
            }
            return false;

            bool TryControl(GameLiving target)
            {
                foreach (Spell spell in BotBody.CrowdControlSpells.OrderByDescending(s=>s.SpellType==eSpellType.Mesmerize).ThenByDescending(s=>s.Radius).ThenByDescending(s=>s.Level))
                {
                    if (spell.Level>Body.Level || Body.GetSkillDisabledDuration(spell)>0 || Body.Mana<BotBody.PowerCost(spell) ||
                        spell.CastTime>0 && Body.IsBeingInterrupted && !spell.Uninterruptible) continue;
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
                bool started=CheckOffensiveSpells(spell);
                if (!started) { Body.TargetObject=previous; return false; }
                _pvpControlSpellId=spell.ID; _pvpControlCastUntil=GameLoop.GameLoopTime+spell.CastTime+2000;
                return true;
            }
        }
    }
}
