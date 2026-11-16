using System.Linq;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;

namespace DOL.GS
{
    /// <summary>
    /// A mesmerized player-versus-player target is left alone while another enemy is free. Owner 2026-11-16: the reservations a bot made
    /// on the target it was about to crowd-control are gone; they kept every other bot of the realm from attacking a target whose
    /// mesmerize did not land (a comrade's Armsman hit a Druid for minutes while the group's Hero and the passing groups stood by).
    /// </summary>
    public static class BotPvpCrowdControl
    {
        private sealed class FreeEnemyScan { public long Until; public int Free, Allies; }
        private static readonly ConditionalWeakTable<GameBot, FreeEnemyScan> FreeEnemyScans = new();
        public const ushort FreeEnemyRadius = 1500;
        public static bool PlayerLike(GameLiving living) => living is GamePlayer or GameBot ||
            living is GameNPC npc && npc.Brain is IControlledBrain pet && pet.GetLivingOwner() is IGamePlayer;
        public static bool Protected(GameLiving attacker, GameLiving target)
        {
            if (!PlayerLike(target) || attacker == null || target.Realm == attacker.Realm || target.Realm == eRealm.None) return false;
            GameBot bot = attacker as GameBot;
            if (bot == null && attacker is GameNPC npc && npc.Brain is IControlledBrain pet) bot = pet.GetLivingOwner() as GameBot;
            if (bot == null) return false;
            if (CompanionPvpEngagement.Focused(attacker, target) || CompanionPvpEngagement.Defending(attacker, target)) return false;
            // A real player's explicit attack remains authoritative.
            if (bot.Owner is GamePlayer player && player.IsAttacking && player.TargetObject == target) return false;
            return target.IsMezzed && OtherEnemyFree(bot, out int free, out int allies) && !FinishMezzed(target.HealthPercent, allies, free);
        }
        // Owner 2026-10-30: a mesmerized enemy that is hurt (under half health) or outnumbered by manifest odds (twice as
        // many of ours near as free enemies, at least two) is finished by whoever fights it, mez or not.
        public const int FinishMezzedHealthPercent = 50;

        public static bool FinishMezzed(int targetHealthPercent, int allies, int freeEnemies) =>
            targetHealthPercent < FinishMezzedHealthPercent || allies >= 2 && allies >= 2 * freeEnemies;

        // Owner 2026-10-27: a mesmerized enemy is left alone only while another enemy is still free to fight nearby.
        // Once the mez is all that is left, the bots finish it instead of walking away from it.
        // Plain realm checks, not LegalEnemy: that asks the server rules, which ask this class again.
        // One scan a second per bot; it also counts the bot's allies (itself included) for FinishMezzed.
        private static bool OtherEnemyFree(GameBot bot, out int free, out int allies)
        {
            FreeEnemyScan scan = FreeEnemyScans.GetOrCreateValue(bot);
            lock (scan)
            {
                long now = GameLoop.GameLoopTime;
                if (now >= scan.Until)
                {
                    scan.Until = now + 1000;
                    GameLiving[] near = bot.GetPlayersInRadius(FreeEnemyRadius).Cast<GameLiving>()
                        .Concat(bot.GetNPCsInRadius(FreeEnemyRadius).Where(PlayerLike))
                        .Where(t => t != bot && t.IsAlive && t.ObjectState == GameObject.eObjectState.Active &&
                            !t.IsMezzed && !t.IsStealthed && t.Realm != eRealm.None).ToArray();
                    scan.Free = near.Count(t => t.Realm != bot.Realm);
                    scan.Allies = 1 + near.Count(t => t.Realm == bot.Realm);
                }
                free = scan.Free;
                allies = scan.Allies;
                return scan.Free > 0;
            }
        }

    }
}
