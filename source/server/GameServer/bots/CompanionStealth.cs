using System;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;

namespace DOL.GS
{
    /// <summary>
    /// /spawn companions with Stealth hide when their player does (owner 2026-10-28: sneaking through dungeons, ambushes in
    /// RvR). A companion follows the same rules a player's Stealth click does (StealthSpecHandler): not in combat,
    /// attacking or casting, not mesmerized or stunned, and not inside an enemy's "too close to hide" circle, which shrinks
    /// with its Stealth spec against the enemy's level (doubled by Detect Hidden). A Minstrel drops its songs first, as a
    /// player must. While its player stays hidden and nothing is fighting it, it casts nothing (a cast reveals the caster).
    /// It comes out of stealth as soon as its player does (attacking, /stealth again, dying, leaving the group) or when it
    /// is drawn into a fight itself (BotBrain.AttackMostWanted reveals a bot with a target). The companion rule does not
    /// affect gamebots; the maintain also clears an autonomous stealth class that is in a mixed group (owner 2026-12-03).
    /// </summary>
    public static class CompanionStealth
    {
        private const long LookMilliseconds = 1_000;
        private sealed class State { public long NextLook; }
        private static readonly ConditionalWeakTable<GameBot, State> States = new();

        public static bool CanStealth(GameBot bot) => (bot?.GetSpecializationByName(Specs.Stealth)?.Level ?? 0) > 0;

        /// <summary>The companion's player when that player is hidden and the companion is with them.</summary>
        public static GamePlayer StealthedLeader(GameBot bot) =>
            bot is { IsTemporaryGroupHelper: true, IsAutonomousWorldBot: false, IsAlive: true } &&
            bot.PlayerGroupLeader is { IsAlive: true, IsStealthed: true } leader && leader.Group != null &&
            bot.Group == leader.Group && leader.CurrentRegionID == bot.CurrentRegionID
                ? leader
                : null;

        /// <summary>A companion hidden with its player stays hidden while it has no fight of its own.</summary>
        public static bool HoldsStealth(GameBot bot) => bot != null && bot.IsStealthed && StealthedLeader(bot) != null &&
            BotRvrAmbush.GroupMayStealth(bot);

        private static bool InOwnFight(GameBot bot) =>
            bot.InCombat || bot.attackComponent?.AttackState == true || bot.Brain is BotBrain { HasAggro: true };

        /// <summary>A stealthing companion casts nothing while its player is hidden and nothing fights it.</summary>
        public static bool SuppressesCasting(GameBot bot) =>
            bot != null && StealthedLeader(bot) != null && CanStealth(bot) && BotRvrAmbush.GroupMayStealth(bot) && !InOwnFight(bot);

        public static void Maintain(GameBot bot)
        {
            // Owner 2026-12-03: an autonomous stealth class already hidden when it joins a mixed group is taken out
            // of stealth; the group cannot hide as a whole and the stealth speed would make the party wait for it.
            if (bot is { IsAutonomousWorldBot: true })
            {
                if (bot.IsAlive && bot.Group != null &&
                    BotRvrAmbush.ShouldLeaveGroupStealth(true, bot.IsStealthed, true,
                        BotRvrAmbush.GroupMayStealth(bot)))
                    bot.Stealth(false);
                return;
            }

            if (bot is not { IsTemporaryGroupHelper: true, IsAutonomousWorldBot: false })
                return;
            GamePlayer leader = StealthedLeader(bot);
            // Owner 2026-11-20: a stealth class in a group plays as an attacker without stealth, unless every member of the group can stealth.
            bool groupMayStealth = BotRvrAmbush.GroupMayStealth(bot);
            if (bot.IsStealthed)
            {
                if (leader == null || !groupMayStealth)
                    bot.Stealth(false);
                return;
            }
            if (leader == null || !CanStealth(bot) || !groupMayStealth)
                return;

            State state = States.GetOrCreateValue(bot);
            long now = GameLoop.GameLoopTime;
            if (now < state.NextLook)
                return;
            state.NextLook = now + LookMilliseconds;
            if (!MayHide(bot))
                return;

            // Songs and pulsing spells cannot run in stealth: a Minstrel stops them, as a player has to.
            foreach (ECSPulseEffect pulse in bot.effectListComponent.GetPulseEffects())
                pulse.End();
            bot.Stealth(true);
        }

        public static bool MayHide(GameBot bot)
        {
            if (!bot.IsAlive || InOwnFight(bot) || bot.IsCasting || bot.castingComponent?.HasPendingSkillRequests == true ||
                bot.IsMezzed || bot.IsStunned)
                return false;
            int stealth = Math.Min(50, bot.GetModifiedSpecLevel(Specs.Stealth));
            foreach (GamePlayer player in bot.GetPlayersInRadius(2_048))
                if (player.IsAlive && player.ObjectState == GameObject.eObjectState.Active &&
                    GameServer.ServerRules.IsAllowedToAttack(player, bot, true) &&
                    TooClose(bot, player, player.Level, stealth, player.HasAbility(Abilities.DetectHidden)))
                    return false;
            foreach (GameNPC npc in bot.GetNPCsInRadius(1_024))
                if (npc != bot && npc.IsAlive && npc.ObjectState == GameObject.eObjectState.Active &&
                    GameServer.ServerRules.IsAllowedToAttack(npc, bot, true) &&
                    TooClose(bot, npc, npc.Level, stealth, false))
                    return false;
            return true;
        }

        /// <summary>The "impossible to hide" circle of StealthSpecHandler.IsObjectTooClose.</summary>
        public static int HideRadius(int enemyLevel, int stealthLevel, bool detectHidden)
        {
            float enemy = Math.Max(1f, enemyLevel);
            float stealth = Math.Min(50, stealthLevel);
            return (int)(detectHidden ? 2048f - 1792f * stealth / enemy : 1024f - 896f * stealth / enemy);
        }

        private static bool TooClose(GameBot bot, GameObject enemy, int enemyLevel, int stealth, bool detectHidden)
        {
            int radius = HideRadius(enemyLevel, stealth, detectHidden);
            return radius > 0 && enemy.IsWithinRadius(bot, radius);
        }
    }
}
