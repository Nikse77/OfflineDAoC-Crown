using System;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-17 (/checkbot): everything useful to tell what a bot is doing, read only. Works on any realm and on
    /// every kind of bot (autonomous gamebot, companion, temporary helper).
    /// </summary>
    public static class AutonomousBotCheck
    {
        public static List<string> Describe(GameBot bot)
        {
            var info = new List<string>();
            AddIdentity(info, bot);
            AddBody(info, bot);
            AddAction(info, bot);
            AddGroup(info, bot);
            AddObjective(info, bot);
            AddController(info, bot);
            return info;
        }

        private static string Percent(GameLiving living) => $"{living.HealthPercent}%";

        private static string Describe(GameObject target) => target switch
        {
            null => "none",
            GameLiving living => $"{living.Name} (level {living.Level}{(living is GameBot other ? $" {other.ClassName}" : string.Empty)}, " +
                                 $"health {living.HealthPercent}%, {(living.IsAlive ? "alive" : "dead")})",
            _ => target.Name,
        };

        private static void AddIdentity(List<string> info, GameBot bot)
        {
            string kind = bot.IsTemporaryGroupHelper ? "temporary group helper"
                : bot.IsPlayerLedGroup ? $"autonomous bot in the party of {bot.PlayerGroupLeader.Name}"
                : bot.IsAutonomousWorldBot ? "autonomous gamebot"
                : bot.Owner != null ? $"companion of {bot.Owner.Name}"
                : "bot";
            info.Add("+ Who:");
            info.Add($"{bot.Name}  |  {bot.ClassName}  |  level {bot.Level}  |  {GlobalConstants.RealmToName(bot.Realm)}  |  {kind}");
            info.Add($"Alive:  {bot.IsAlive}  |  Database id:  {bot.DatabaseID}  |  Stance:  {bot.Stance}");
        }

        private static void AddBody(List<string> info, GameBot bot)
        {
            info.Add("");
            info.Add("+ Place and state:");
            info.Add($"Region {bot.CurrentRegionID}  |  zone {bot.CurrentZone?.Description ?? "?"}  |  x {bot.X}  y {bot.Y}  z {bot.Z}");
            info.Add($"Health {Percent(bot)}  |  mana {bot.ManaPercent}%  |  endurance {bot.EndurancePercent}%");
            info.Add($"Moving:  {bot.IsMoving}  |  speed {bot.movementComponent.CurrentSpeed} / {bot.movementComponent.MaxSpeed}  |  sitting {bot.IsSitting}  |  client seated {bot.IsSittingForClient}");
            var effects = new List<string>();
            if (bot.IsStunned) effects.Add("stunned");
            if (bot.IsMezzed) effects.Add("mezzed");
            if (bot.IsSilenced) effects.Add("silenced");
            if (bot.IsDisarmed) effects.Add("disarmed");
            info.Add($"Held by:  {(effects.Count == 0 ? "nothing" : string.Join(", ", effects))}");
            var flags = new List<string>();
            if (bot.WaitingAtFrontierKeep) flags.Add("waiting at the frontier keep");
            if (bot.IsReturningAfterRelease) flags.Add("returning after release");
            if (bot.IsOnStableMasterRoute) flags.Add($"on a stable route to {bot.StableRouteDestination}");
            if (bot.IsRecoveryResting) flags.Add("resting to recover");
            if (bot.DuelPartner != null) flags.Add($"in a duel with {bot.DuelPartner.Name}");
            if (flags.Count > 0) info.Add($"Also:  {string.Join(", ", flags)}");
        }

        private static void AddAction(List<string> info, GameBot bot)
        {
            info.Add("");
            info.Add("+ Action:");
            info.Add($"In combat:  {bot.InCombat}  |  attacking {bot.IsAttacking}  |  casting {bot.IsCasting}" +
                     (bot.IsCasting ? $" ({bot.CurrentSpellHandler?.Spell?.Name ?? "?"})" : string.Empty));
            info.Add($"Target:  {Describe(bot.TargetObject)}" +
                     (bot.TargetObject != null ? $"  |  distance {bot.GetDistanceTo(bot.TargetObject)}" : string.Empty));
            if (bot.Brain is BotBrain brain)
            {
                info.Add($"Aggression:  {brain.AggressionState}  |  walk {brain.WalkState}  |  has aggro {brain.HasAggro}" +
                         $"  |  highest threat {Describe(brain.LastHighestThreatInAttackRange)}");
                if (brain.BotBody?.IsAutonomousWorldBot == true && brain.MerchantServiceWaitMilliseconds > 0)
                    info.Add($"Waiting for a merchant service:  {brain.MerchantServiceWaitMilliseconds / 1000} s");
            }
            GameNPC pet = bot.ControlledBrain?.Body;
            if (pet != null)
                info.Add($"Pet:  {pet.Name}  |  {(pet.IsAlive ? $"health {pet.HealthPercent}%" : "dead")}  |  target {Describe(pet.TargetObject)}");
        }

        private static void AddGroup(List<string> info, GameBot bot)
        {
            info.Add("");
            info.Add("+ Group:");
            Group group = bot.Group;
            if (group == null)
            {
                info.Add("No group");
                return;
            }
            List<GameLiving> members = group.GetMembersInTheGroup();
            info.Add($"{members.Count} members  |  leader {group.LivingLeader?.Name ?? "?"}  |  " +
                     AutonomousRvrRoster.Summary(members.OfType<GameBot>().Select(AutonomousRvrRoster.RolesOf)));
            foreach (GameLiving member in members)
            {
                string memberClass = (member as GameBot)?.ClassName ?? (member as GamePlayer)?.CharacterClass?.Name ?? "?";
                info.Add($"  {member.Name} ({memberClass}, level {member.Level}): health {member.HealthPercent}%, " +
                         $"{(member.IsAlive ? "alive" : "dead")}, distance {(member == bot ? 0 : bot.GetDistanceTo(member))}" +
                         (member.InCombat ? ", in combat" : string.Empty));
            }
            string session = AutonomousBotGroupCoordinator.DescribeSession(group);
            if (session != null) info.Add($"Plan:  {session}");
        }

        private static void AddObjective(List<string> info, GameBot bot)
        {
            info.Add("");
            info.Add("+ Objective:");
            OfflineWorldBotRecord record = bot.PersistentRecord;
            if (record == null)
            {
                info.Add("No saved record (companion or helper)");
                return;
            }
            info.Add($"Kind:  {record.ObjectiveKind}  |  phase {Or(record.ObjectivePhase)}  |  PvE mode {Or(record.ObjectivePveMode)}");
            info.Add($"Goal:  {Or(record.CurrentGoal)}");
            info.Add($"Activity:  {Or(record.Activity)}");
            info.Add($"Target:  {Or(record.TargetName)}  |  travelling to {Or(record.TravelDestination)}");
            info.Add($"Progress:  {Or(record.ObjectiveProgress)}  |  kills {record.ObjectivePveKills} / {record.ObjectivePveKillTarget}");
            info.Add($"Assigned:  {LocalTime(record.ObjectiveAssignedUtc)}  |  expires {LocalTime(record.ObjectiveExpiresUtc)}");
            info.Add($"Last progress:  {LocalTime(record.LastMeaningfulProgressUtc)}  |  recoveries {record.RecoveryCount}  |  deaths {record.DeathCount}");
            info.Add($"Money:  {Money.GetString(record.MoneyCopper)}  |  realm points {bot.AutonomousRealmPoints}  |  unspent spec points {record.UnspentSpecPoints}");
        }

        private static void AddController(List<string> info, GameBot bot)
        {
            if (bot.Brain is not BotBrain { AutonomousController: { } controller }) return;
            string[] lines = controller.DescribeForCheck().ToArray();
            if (lines.Length == 0) return;
            info.Add("");
            info.Add("+ What the autonomous controller is working on:");
            info.AddRange(lines);
        }

        /// <summary>Owner 2026-11-17: a time saved in UTC, shown in the server's local time like the rest of the check. Pure.</summary>
        public static string LocalTime(string utcText, TimeZoneInfo zone = null)
        {
            if (string.IsNullOrWhiteSpace(utcText)) return "-";
            if (!DateTime.TryParse(utcText, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out DateTime utc))
                return utcText;
            return TimeZoneInfo.ConvertTimeFromUtc(utc, zone ?? TimeZoneInfo.Local).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string Or(string text) => string.IsNullOrWhiteSpace(text) ? "-" : text;
    }
}
