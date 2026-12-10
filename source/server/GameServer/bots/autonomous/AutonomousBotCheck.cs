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
        // The DetailWindow packet carries at most 2048 bytes (PacketLib168.MAX_PACKET_LENGTH).
        // Keep a small margin for the packet header; the client lines are trimmed from the end whole.
        private const int ClientPacketLimit = 2040;

        public static List<string> Describe(GameBot bot)
        {
            var info = new List<string>();
            AddIdentity(info, bot);
            AddDoing(info, bot, blankBefore: true);
            AddState(info, bot, blankBefore: true);
            AddGroup(info, bot, blankBefore: true, compactMembers: false);
            AddProgress(info, bot, blankBefore: true, compactResources: false);
            return info;
        }

        /// <summary>The compact in-game window: no blank lines, short member rows and money/RP on one row.</summary>
        public static List<string> DescribeForClient(GameBot bot)
        {
            var info = new List<string>();
            AddIdentity(info, bot);
            AddDoing(info, bot, blankBefore: true);
            AddState(info, bot, blankBefore: true);
            AddGroup(info, bot, blankBefore: true, compactMembers: true);
            AddProgress(info, bot, blankBefore: true, compactResources: true);
            return info;
        }

        /// <summary>Removes whole lines from the end until the DetailWindow packet fits.</summary>
        public static List<string> FitForClient(IReadOnlyList<string> lines, string caption)
        {
            var fitted = new List<string>(lines);
            while (fitted.Count > 0 && ClientPacketSize(fitted, caption) > ClientPacketLimit)
                fitted.RemoveAt(fitted.Count - 1);
            return fitted;
        }

        private static int ClientPacketSize(IReadOnlyList<string> lines, string caption)
        {
            int size = 1 + Math.Min(byte.MaxValue, caption?.Length ?? 0) + 1; // caption + trailing zero
            foreach (string line in lines)
            {
                size += 1; // line number
                int length = line?.Length ?? 0;
                while (length > byte.MaxValue)
                {
                    size += 1 + byte.MaxValue;
                    length -= byte.MaxValue;
                    size += 1; // line number of the continuation
                }
                size += 1 + length;
                if (size > ClientPacketLimit) break;
            }
            return size;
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
            info.Add("+ WHO");
            info.Add($"{bot.Name}  |  {bot.ClassName}  |  level {bot.Level}  |  {GlobalConstants.RealmToName(bot.Realm)}  |  {kind}");
            info.Add($"Alive:  {bot.IsAlive}  |  Database id:  {bot.DatabaseID}  |  Stance:  {bot.Stance}");
        }

        private static void AddDoing(List<string> info, GameBot bot, bool blankBefore)
        {
            if (blankBefore) info.Add("");
            info.Add("+ DOING");
            OfflineWorldBotRecord record = bot.PersistentRecord;
            if (record != null)
                info.Add($"Activity:  {Or(record.Activity)}");
            info.Add($"Target now:  {Describe(bot.TargetObject)}" +
                     (bot.TargetObject != null ? $"  |  distance {bot.GetDistanceTo(bot.TargetObject)}" : string.Empty));
            info.Add($"In combat:  {bot.InCombat}  |  attacking {bot.IsAttacking}  |  casting {bot.IsCasting}" +
                     (bot.IsCasting ? $" ({bot.CurrentSpellHandler?.Spell?.Name ?? "?"})" : string.Empty));
            if (bot.Brain is BotBrain brain)
                info.Add($"Aggression:  {brain.AggressionState}  |  walk {brain.WalkState}  |  has aggro {brain.HasAggro}" +
                         $"  |  highest threat {Describe(brain.LastHighestThreatInAttackRange)}");
            info.Add($"Moving:  {bot.IsMoving}  |  speed {bot.movementComponent.CurrentSpeed} / {bot.movementComponent.MaxSpeed}  |  sitting {bot.IsSitting}  |  client seated {bot.IsSittingForClient}");
            if (bot.Brain is BotBrain waiting && waiting.BotBody?.IsAutonomousWorldBot == true &&
                waiting.MerchantServiceWaitMilliseconds > 0)
                info.Add($"Waiting for a merchant service:  {waiting.MerchantServiceWaitMilliseconds / 1000} s");
            if (record == null)
            {
                info.Add("Objective:  no saved record (companion or helper)");
            }
            else
            {
                info.Add($"Progress:  {Or(record.ObjectiveProgress)}  |  kills {record.ObjectivePveKills} / {record.ObjectivePveKillTarget}");
                info.Add($"Objective target:  {Or(record.TargetName)}  |  travelling to {Or(record.TravelDestination)}");
                info.Add($"Objective:  {record.ObjectiveKind}  |  phase {Or(record.ObjectivePhase)}  |  PvE mode {Or(record.ObjectivePveMode)}");
            }
            if (bot.Brain is BotBrain { AutonomousController: { } controller })
            {
                string[] lines = controller.DescribeForCheck().ToArray();
                if (lines.Length > 0)
                {
                    info.Add("Controller:");
                    foreach (string line in lines) info.Add("  " + line);
                }
            }
            if (record != null)
                info.Add($"Goal:  {Or(record.CurrentGoal)}");
        }

        private static void AddState(List<string> info, GameBot bot, bool blankBefore)
        {
            if (blankBefore) info.Add("");
            info.Add("+ STATE");
            info.Add($"Position:  region {bot.CurrentRegionID}  |  zone {bot.CurrentZone?.Description ?? "?"}  |  x {bot.X}  y {bot.Y}  z {bot.Z}");
            info.Add($"Health:  {Percent(bot)}  |  mana {bot.ManaPercent}%  |  endu {bot.EndurancePercent}%");
            var effects = new List<string>();
            if (bot.IsStunned) effects.Add("stunned");
            if (bot.IsMezzed) effects.Add("mezzed");
            if (bot.IsSilenced) effects.Add("silenced");
            if (bot.IsDisarmed) effects.Add("disarmed");
            info.Add($"Held by:  {(effects.Count == 0 ? "nothing" : string.Join(", ", effects))}");
            GameNPC pet = bot.ControlledBrain?.Body;
            if (pet != null)
                info.Add($"Pet:  {pet.Name}  |  {(pet.IsAlive ? $"health {pet.HealthPercent}%" : "dead")}  |  target {Describe(pet.TargetObject)}");
            var flags = new List<string>();
            if (bot.WaitingAtFrontierKeep) flags.Add("waiting at the frontier keep");
            if (bot.IsReturningAfterRelease) flags.Add("returning after release");
            if (bot.IsOnStableMasterRoute) flags.Add($"on a stable route to {bot.StableRouteDestination}");
            if (bot.IsRecoveryResting) flags.Add("resting to recover");
            if (bot.DuelPartner != null) flags.Add($"in a duel with {bot.DuelPartner.Name}");
            if (flags.Count > 0) info.Add($"Also:  {string.Join(", ", flags)}");
        }

        private static void AddGroup(List<string> info, GameBot bot, bool blankBefore, bool compactMembers)
        {
            if (blankBefore) info.Add("");
            info.Add("+ GROUP");
            Group group = bot.Group;
            if (group == null)
            {
                info.Add("No group");
                return;
            }
            List<GameLiving> members = group.GetMembersInTheGroup();
            info.Add($"{members.Count} members  |  leader {group.LivingLeader?.Name ?? "?"}");
            string roles = AutonomousRvrRoster.Summary(members.OfType<GameBot>().Select(AutonomousRvrRoster.RolesOf));
            if (!string.IsNullOrWhiteSpace(roles)) info.Add(roles);
            foreach (GameLiving member in members)
            {
                string memberClass = (member as GameBot)?.ClassName ?? (member as GamePlayer)?.CharacterClass?.Name ?? "?";
                if (compactMembers)
                {
                    string health = member.IsAlive ? $"{member.HealthPercent}%" : "dead";
                    string distance = (member == bot ? 0 : bot.GetDistanceTo(member)).ToString();
                    info.Add($"  {member.Name} {memberClass} L{member.Level} {health} dist {distance}" +
                             (member.InCombat ? " combat" : string.Empty));
                }
                else
                {
                    info.Add($"  {member.Name} ({memberClass}, level {member.Level}): health {member.HealthPercent}%, " +
                             $"{(member.IsAlive ? "alive" : "dead")}, distance {(member == bot ? 0 : bot.GetDistanceTo(member))}" +
                             (member.InCombat ? ", in combat" : string.Empty));
                }
            }
            string session = AutonomousBotGroupCoordinator.DescribeSession(group);
            if (session != null) info.AddRange(FormatPlan(session));
        }

        /// <summary>The plan line is split in two balanced lines: it is too long for one row in the window.</summary>
        private static IEnumerable<string> FormatPlan(string session)
        {
            string[] parts = session.Split(" | ", StringSplitOptions.None);
            if (parts.Length <= 1)
            {
                yield return $"Plan:  {session}";
                yield break;
            }

            int split = 1;
            int bestDifference = int.MaxValue;
            for (int i = 1; i < parts.Length; i++)
            {
                int firstLength = string.Join(" | ", parts.Take(i)).Length;
                int secondLength = string.Join(" | ", parts.Skip(i)).Length;
                int difference = Math.Abs(firstLength - secondLength);
                if (difference < bestDifference)
                {
                    bestDifference = difference;
                    split = i;
                }
            }
            yield return $"Plan:  {string.Join(" | ", parts.Take(split))}";
            yield return $"       {string.Join(" | ", parts.Skip(split))}";
        }

        private static void AddProgress(List<string> info, GameBot bot, bool blankBefore, bool compactResources)
        {
            if (blankBefore) info.Add("");
            info.Add("+ PROGRESS");
            OfflineWorldBotRecord record = bot.PersistentRecord;
            if (record == null)
            {
                info.Add("No saved record (companion or helper)");
                return;
            }
            info.Add($"Assigned:  {LocalTime(record.ObjectiveAssignedUtc)}  |  expires {LocalTime(record.ObjectiveExpiresUtc)}");
            info.Add($"Last progress:  {LocalTime(record.LastMeaningfulProgressUtc)}  |  recoveries {record.RecoveryCount}  |  deaths {record.DeathCount}");
            if (compactResources)
                info.Add($"Money/RP:  {Money.GetPlatinum(record.MoneyCopper)}p {Money.GetGold(record.MoneyCopper)}g  |  RP {bot.AutonomousRealmPoints}  |  spec {record.UnspentSpecPoints}");
            else
            {
                info.Add($"Money:  {Money.GetString(record.MoneyCopper)}");
                info.Add($"Realm points:  {bot.AutonomousRealmPoints}  |  unspent spec points {record.UnspentSpecPoints}");
            }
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
