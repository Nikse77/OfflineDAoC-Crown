using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace DOL.GS
{
    // Group-local, short-lived claims. No database work or additional timers.
    public static class BotGroupSupport
    {
        public static bool CanFinishResurrectionBeforeRelease(long castStarted, long deadline, long now, int castTime) =>
            castStarted > 0 && castStarted <= deadline && now >= castStarted &&
            now < castStarted + Math.Clamp((long)castTime + 2000, 2000, 60000);

        public static bool HasCorpseLineOfSight(GameBot caster, GameLiving corpse) =>
            caster.CurrentZone?.IsDungeon != true ||
            !PathfindingProvider.Instance.IsAvailable || !PathfindingProvider.Instance.HasNavmesh(caster.CurrentZone) ||
            PathfindingProvider.Instance.HasLineOfSight(caster.CurrentZone,
                new(caster.X, caster.Y, caster.Z), new(corpse.X, corpse.Y, corpse.Z),
                PathfindingProvider.Instance.DefaultFilters);
        private sealed class State
        {
            public readonly object Sync = new();
            public readonly CompanionRaidResurrectionReservations<GameLiving> Resurrection = new();
            public readonly Dictionary<GameBot, HealClaim> Heals = new();
        }
        private sealed record HealClaim(GameLiving Target, Spell Spell, long Started, long Expires);
        private static readonly ConditionalWeakTable<object, State> States = new();

        public static int CombatResurrectionBudget(int healers, int criticalMembers) =>
            Math.Max(0, Math.Min(healers / 2, healers - Math.Max(1, criticalMembers)));

        public static double ProjectedHealthPercent(int health, int maxHealth, double incoming) =>
            100.0 * (health + Math.Max(0, incoming)) / Math.Max(1, maxHealth);

        /// <summary>Owner 2026-11-23: the player-first rule for a persistent bot invited into a player's
        /// group: every human player before non-players, and between players the one with less health.
        /// Temporary companions apply the equivalent rule in TemporaryCompanionPetHealing.</summary>
        public static bool PreferPlayerFirst(GameLiving candidate, GameLiving current)
        {
            if (candidate == null) return false;
            if (current == null) return true;
            bool candidateIsPlayer = candidate is GamePlayer;
            bool currentIsPlayer = current is GamePlayer;
            if (candidateIsPlayer != currentIsPlayer) return candidateIsPlayer;
            return candidate.HealthPercent < current.HealthPercent;
        }

        /// <summary>Owner 2026-11-23: players before non-players, then the one with less health.</summary>
        public static IEnumerable<GameLiving> PlayerFirstByHealth(IEnumerable<GameLiving> members) =>
            members.OrderBy(member => member is GamePlayer ? 0 : 1).ThenBy(member => member.HealthPercent);

        private static bool UnderAttack(GameBot bot) => bot.IsBeingInterruptedByOther ||
            GameLoop.GameLoopTime - bot.LastAttackedByEnemyTick < 3000 ||
            bot.attackComponent.AttackerTracker.Attackers.Any(a => a.IsAlive && a.TargetObject == bot);

        public static bool ContinueResurrection(GameBot bot)
        {
            if (bot.Group != null && bot.IsAlive && !bot.IsCrowdControlled && !bot.IsSilenced && !UnderAttack(bot))
                return true;
            bot.StopCurrentSpellcast();
            CancelResurrection(bot);
            return false;
        }

        public static void CancelResurrection(GameBot bot)
        {
            // The scope is null when the group was disbanded since the check above (the brain runs on a worker thread).
            if (bot.Group != null && AutonomousRealmRaid.SupportScope(bot) is { } scope && States.TryGetValue(scope, out State state))
                state.Resurrection.ReleaseCaster(bot);
        }

        /// <summary>
        /// Power a bot must have to take a resurrection: half its power or more (for a higher-level corpse) keeps a
        /// gamebot healer's reserve for healing. Owner 2026-10-27: a /spawn companion needs only the spell's real
        /// cost; its healers spent their power healing in the battlegrounds and never raised a fallen companion.
        /// </summary>
        public static int ResurrectionReserve(GameBot bot, Spell spell, GameLiving corpse) =>
            bot.IsTemporaryGroupHelper && !bot.IsAutonomousWorldBot
                ? bot.PowerCost(spell)
                : (int)(bot.MaxMana * Math.Max(.1f, .5f + (corpse.Level - bot.Level) / (float)Math.Max(1, (int)bot.Level)));

        public static GameLiving ReserveResurrection(GameBot bot, Spell spell)
        {
            if (bot.Group == null || !bot.IsAlive || bot.IsCasting || bot.IsCrowdControlled || bot.IsSilenced || UnderAttack(bot))
                return null;
            int range = bot.castingComponent.CalculateSpellRange(spell);
            // A wounded party elsewhere in the dungeon cannot consume this
            // room's healer budget. The shared reservation still prevents two
            // parties assigning a resurrector to the same corpse.
            var members = AutonomousRealmRaid.SupportMembers(bot)
                .Where(m => m.ObjectState == GameObject.eObjectState.Active &&
                    m.CurrentRegionID == bot.CurrentRegionID && bot.IsWithinRadius(m, range)).ToArray();
            bool combat = members.Any(m => m.IsAlive && m.InCombat);
            int healers = members.OfType<GameBot>().Count(b => b.IsAlive && b.CanCastHealSpells &&
                b.CurrentRegionID == bot.CurrentRegionID && !b.IsCrowdControlled && !b.IsSilenced && !UnderAttack(b) && b.ManaPercent >= 20);
            // Keep at least half the available healers healing during combat.
            int critical = members.Count(m => m.IsAlive && m.CurrentRegionID == bot.CurrentRegionID && m.HealthPercent < 35);
            int budget = combat ? CombatResurrectionBudget(healers, critical) : healers;
            // 2026-10-31 06:57: the group was disbanded between the check above and here, the scope came back null and
            // ConditionalWeakTable threw (ArgumentNullException 'key'): the bot's whole turn was lost.
            object scope = AutonomousRealmRaid.SupportScope(bot);
            if (scope == null) return null;
            State state = States.GetOrCreateValue(scope);
            foreach (GameLiving corpse in members.Where(m => !m.IsAlive && m.ObjectState == GameObject.eObjectState.Active &&
                m.CurrentRegionID == bot.CurrentRegionID && bot.IsWithinRadius(m, range)).OrderBy(m => m is GamePlayer ? 0 : 1).ThenBy(bot.GetDistanceTo))
            {
                if (!HasCorpseLineOfSight(bot, corpse)) continue;
                if (corpse.TempProperties.GetProperty<GameLiving>("RESURRECT_CASTER") != null) continue;
                int cost = ResurrectionReserve(bot, spell, corpse);
                if (bot.Mana < cost) continue;
                // Owner 2026-10-30: raise fallen members as soon as possible, in combat too. Healers are held back only
                // while someone is in real danger; a lone healer otherwise never raised anyone until the fight ended.
                bool guarding = combat && critical > 0;
                if (state.Resurrection.TryReserve(bot, corpse, GameLoop.GameLoopTime, spell.CastTime,
                    true, guarding, guarding ? budget + 1 : healers, false, bot.CanCastHealSpells)) return corpse;
            }
            return null;
        }

        /// <summary>
        /// Diagnostic only: the first check that stops this bot reserving a resurrection of
        /// <paramref name="corpse"/>. Mirrors ReserveResurrection without reserving anything.
        /// </summary>
        /// <summary>A resurrector with power and a waiting corpse in range pauses chant and song upkeep.</summary>
        public static bool ResurrectionOutranksUpkeep(bool hasResurrection, bool grouped, bool enoughPower, bool corpseWaitingInRange) =>
            hasResurrection && grouped && enoughPower && corpseWaitingInRange;

        /// <summary>
        /// Owner 2026-11-28: the group's "no raise under attack" rule applies only to a group
        /// member's corpse. An army raise of a realm-mate outside the party is left to its own
        /// quiet/claim rules; otherwise the group check cancelled it one tick after it began and
        /// the healer retried every three seconds.
        /// </summary>
        public static bool IsGroupResurrectionTarget(Group group, GameLiving target) =>
            group != null && target != null && group.IsInTheGroup(target);

        public const string BlockCasting = "casting another spell";
        public const string BlockInterrupted = "being interrupted";
        public const string BlockUnderAttack = "under attack";
        public const string BlockNoPower = "not enough power";
        public const string BlockCorpseTaken = "another resurrection is already pending on the corpse";
        public const string BlockReservationRefused = "the shared reservation refused (another resurrector holds it, or healers are needed for combat)";

        public const string BlockCastRefused = "the resurrection cast was refused";

        /// <summary>
        /// Owner 2026-11-18: every reason a resurrector has not cast yet is normal (busy, interrupted, attacked, out of power, no line of sight,
        /// crowd controlled, on recast, another resurrector on the corpse) except a refused cast, which nothing explains: only that one is reported.
        /// </summary>
        public static bool IsReportableResurrectionBlock(string reason) => reason == BlockCastRefused;

        public static string DescribeResurrectionBlock(GameBot bot, Spell spell, GameLiving corpse)
        {
            if (bot.IsCasting) return BlockCasting;
            if (bot.IsCrowdControlled || bot.IsSilenced) return "crowd controlled or silenced";
            if (UnderAttack(bot)) return BlockUnderAttack;
            if (!HasCorpseLineOfSight(bot, corpse)) return "no line of sight to the corpse";
            if (corpse.TempProperties.GetProperty<GameLiving>("RESURRECT_CASTER") != null) return BlockCorpseTaken;
            int cost = ResurrectionReserve(bot, spell, corpse);
            if (bot.Mana < cost) return $"{BlockNoPower} for the reservation ({bot.Mana}/{cost} of {bot.MaxMana})";
            return BlockReservationRefused;
        }

        /// <summary>The health the heals over time on a living will still give in the next five seconds.</summary>
        private static double HealOverTimeComing(GameLiving target)
        {
            double sum = 0;
            foreach (ECSGameEffect effect in target.effectListComponent.GetEffects(eEffect.HealOverTime))
                if (effect is ECSGameSpellEffect { SpellHandler.Spell: { Frequency: > 0 } hot })
                    sum += Math.Max(0, GameBot.HealAmount(hot, target)) * Math.Max(1, 5_000 / hot.Frequency);
            return sum;
        }

        public static void CancelHeal(GameBot bot)
        {
            if (bot.Group != null && AutonomousRealmRaid.SupportScope(bot) is { } scope && States.TryGetValue(scope, out State state))
                lock (state.Sync) state.Heals.Remove(bot);
        }

        /// <summary>Combat triage never reserves a heal above this; a quiet-party top-up may go to 99%.</summary>
        public const int CombatHealBelowPercent = 80;

        /// <summary>
        /// Owner 2026-11-29: a quiet-party top-up heals a member between 80% and 98%, but the
        /// shared reservation used to discard every target at 80% or more. In a frontier event
        /// every group has shared support, so TopUpQuietParty found its target and then got null
        /// back from the reservation: the healer stood still with full power and never cast.
        /// </summary>
        public static int HealReservationBelowPercent(bool topUp) =>
            topUp ? BotHealerStation.TopUpBelowPercent : CombatHealBelowPercent;

        public static bool IsHealReservationCandidate(int healthPercent, bool topUp) =>
            healthPercent < HealReservationBelowPercent(topUp);

        public static GameLiving ReserveHeal(GameBot bot, Spell spell, GameLiving preferred, bool topUp = false) =>
            ReserveHeal(bot, spell, preferred, topUp, false, null, out _);

        /// <summary>
        /// Owner 2026-12-15 (BossFightTactics): against an epic boss every healer reserves its patient, also in a group outside any raid
        /// (the group is then the scope), and for every single-target heal: the instants too, and a heal over time goes to nobody who
        /// already has one. A heal over time already on a patient counts as a heal coming. A patient whose coming heals already lift it
        /// above the threshold is left to them (<paramref name="preferredCovered"/>: that happened to the healer's own choice). With
        /// <paramref name="tank"/> the tanks below the threshold come first (a main healer).
        /// </summary>
        public static GameLiving ReserveHeal(GameBot bot, Spell spell, GameLiving preferred, bool topUp, bool bossFight,
            Func<GameLiving, bool> tank, out bool preferredCovered)
        {
            preferredCovered = false;
            bool shared = CompanionRaid.IsMember(bot) || AutonomousRealmRaid.HasSharedSupport(bot);
            if (bossFight
                    ? (!shared && bot.Group == null) || !spell.IsHealing || spell.Target != eSpellTarget.REALM
                    : !shared || !spell.IsHealing || spell.Target != eSpellTarget.REALM || spell.IsInstantCast || spell.Duration > 0)
                return preferred;
            bool overTime = spell.Duration > 0;
            object scope = AutonomousRealmRaid.SupportScope(bot);
            if (scope == null) return preferred; // the group was disbanded since the check above
            State state = States.GetOrCreateValue(scope);
            int range = bot.castingComponent.CalculateSpellRange(spell);
            var candidates = AutonomousRealmRaid.SupportMembers(bot).Concat(AutonomousRealmRaid.SupportPets(bot, range)).Concat(
                TemporaryCompanionPetHealing.TriageTargets(bot, range).Cast<GameLiving>());
            // Owner 2026-11-29: the shared warband roster lists only bots. A top-up must
            // still reach every member of the healer's own group, a player included.
            if (topUp && bot.Group != null)
                candidates = candidates.Concat(bot.Group.GetMembersInTheGroup());
            var candidateList = candidates.Distinct().ToArray();
            lock (state.Sync)
            {
                long now = GameLoop.GameLoopTime;
                foreach (var entry in state.Heals.ToArray())
                    if (entry.Value.Expires <= now || !entry.Key.IsAlive || !ReferenceEquals(AutonomousRealmRaid.SupportScope(entry.Key), scope) ||
                        now - entry.Value.Started > 500 && entry.Key.castingComponent.SpellHandler?.Spell != entry.Value.Spell)
                        state.Heals.Remove(entry.Key);
                state.Heals.Remove(bot);
                GameLiving best = null;
                double bestScore = double.MaxValue;
                int belowPercent = HealReservationBelowPercent(topUp);
                (int, double) bestRank = (int.MaxValue, double.MaxValue);
                foreach (GameLiving target in candidateList)
                {
                    if (!target.IsAlive || target.CurrentRegionID != bot.CurrentRegionID || !bot.IsWithinRadius(target, range) || target.HealthPercent >= belowPercent) continue;
                    if (bossFight && overTime && HealOverTimeComing(target) > 0) continue;
                    double incoming = state.Heals.Where(p => p.Value.Target == target).Sum(p => Math.Max(0, GameBot.HealAmount(p.Value.Spell, target)));
                    if (bossFight)
                        incoming += HealOverTimeComing(target);
                    double score = ProjectedHealthPercent(target.Health, target.MaxHealth, incoming);
                    if (score >= (bossFight ? belowPercent : 100))
                    {
                        if (target == preferred) preferredCovered = true;
                        continue;
                    }
                    if (bossFight)
                    {
                        (int, double) rank = BossFightTactics.ReservationRank(tank?.Invoke(target) == true, score);
                        if (rank.CompareTo(bestRank) < 0 || rank.Equals(bestRank) && target == preferred) { best = target; bestRank = rank; }
                        continue;
                    }
                    if (score < bestScore || score == bestScore && target == preferred) { best = target; bestScore = score; }
                }
                if (best != null)
                    state.Heals[bot] = new(best, spell, now, now + Math.Clamp(spell.CastTime + 500, 1000, 15000));
                return best;
            }
        }
    }
}
