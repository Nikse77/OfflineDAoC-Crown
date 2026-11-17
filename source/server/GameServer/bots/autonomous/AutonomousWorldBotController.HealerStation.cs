using System.Linq;
using System.Numerics;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-17: the healing classes stand too far from the fight and too still in RvR. Before the behavior changes, this
    /// measures where a healer really stands in a fight: how far from its leader, from its party and from the enemy, and whether the
    /// party member who needs it most is out of its reach or out of its sight.
    /// </summary>
    public static class AutonomousHealerStation
    {
        public const long IntervalMilliseconds = 30_000;

        /// <summary>Beyond this a member is out of a healer's reach (BotBrain.InSupportReach).</summary>
        public const int HealReach = 2_500;

        public static bool Due(long now, long nextAt) => now >= nextAt;

        /// <summary>The log line's measures; the member fields say "none" for a party with nobody hurt.</summary>
        public static string Format(string className, int enemyDistance, int leaderDistance, int partyDistance, int membersOutOfReach,
            string hurtName, int hurtPercent, int hurtDistance, bool hurtInSight, int manaPercent, bool casting, bool attacking) =>
            $"class={className} enemy={enemyDistance} leader={leaderDistance} partyCenter={partyDistance} outOfReach={membersOutOfReach} " +
            $"mostHurt={(hurtName == null ? "none" : $"\"{hurtName}\" {hurtPercent}% distance={hurtDistance} inSight={hurtInSight}")} " +
            $"mana={manaPercent}% casting={casting} attacking={attacking}";
    }

    public sealed partial class AutonomousWorldBotController
    {
        private long _nextHealerStationLog;

        private void LogHealerStation(GameBot bot, GameLiving enemy)
        {
            if (bot.CharacterClass == null || !AutonomousRvrRoster.IsHealerClass((eCharacterClass)bot.CharacterClass.ID) ||
                !AutonomousHealerStation.Due(GameLoop.GameLoopTime, _nextHealerStationLog))
                return;
            _nextHealerStationLog = GameLoop.GameLoopTime + AutonomousHealerStation.IntervalMilliseconds;

            var others = bot.Group?.GetMembersInTheGroup().Where(member => member != bot && member.IsAlive &&
                member.CurrentRegionID == bot.CurrentRegionID).ToList();
            if (others == null || others.Count == 0) return;

            GameLiving leader = bot.Group.LivingLeader;
            int leaderDistance = leader == null || leader == bot ? 0 : bot.GetDistanceTo(leader);
            int partyDistance = bot.GetDistanceTo(new Point3D((int)others.Average(m => m.X), (int)others.Average(m => m.Y), (int)others.Average(m => m.Z)));
            GameLiving hurt = others.Where(m => m.HealthPercent < 100).OrderBy(m => m.HealthPercent).FirstOrDefault();
            bool inSight = hurt != null && PathfindingProvider.Instance.HasLineOfSight(bot.CurrentZone, new Vector3(bot.X, bot.Y, bot.Z),
                new Vector3(hurt.X, hurt.Y, hurt.Z), PathfindingProvider.Instance.DefaultFilters);

            Log.Info($"AUTONOMOUS_HEALER_STATION bot={bot.Name} id={bot.DatabaseID} region={bot.CurrentRegionID} " +
                     AutonomousHealerStation.Format(bot.CharacterClass.Name, enemy == null ? -1 : bot.GetDistanceTo(enemy), leaderDistance,
                         partyDistance, others.Count(m => bot.GetDistanceTo(m) > AutonomousHealerStation.HealReach), hurt?.Name,
                         hurt?.HealthPercent ?? 0, hurt == null ? 0 : bot.GetDistanceTo(hurt), inSight, bot.ManaPercent, bot.IsCasting,
                         bot.IsAttacking));
        }
    }
}
