using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;

namespace DOL.GS
{
    /// <summary>
    /// Which member fights hold an autonomous group in "Defending traveling group". Any member's
    /// fight anywhere used to freeze the whole group, while members only assist within 2,000
    /// units. Seen in Iarnwood on 2026-10-05: a Warrior fought a level 54 paralyzer alone
    /// somewhere else and the other six stood still indefinitely. Now:
    /// - only a member within 6,000 units of the leader (same region) holds the group, and the
    ///   others walk to help a member fighting beyond assist range;
    /// - aggro or an auto-attack with no real combat (no blow, hit or crowd control) for 60 s
    ///   no longer counts (an unreachable monster cannot hold a group forever).
    /// A fighting member farther away is left to its own fight; the trailing-member release
    /// (AutonomousGroupMemberStall) stops it holding the group's travel.
    /// </summary>
    public static class AutonomousGroupCombat
    {
        public const int HelpRadius = 6_000;
        public const long StaleEngagementMilliseconds = 60_000;

        /// <summary>
        /// Owner 2026-12-14: a helper copies a comrade's enemy only when that comrade is really facing it, within this
        /// distance. Dragon raid of 10:41: healers fresh from Forest Sauvage kept Dagunulf as their target; the help copied it
        /// to the whole army in Dartmoor, ~350,000 units away, and the march leader went off to "help the column".
        /// </summary>
        public const int HelpFoeRadius = 3_000;

        /// <summary>Owner 2026-12-14: the comrade's enemy is one to help against: alive, same region, near the comrade. Pure.</summary>
        public static bool FoeWorthHelping(bool foeAlive, bool sameRegion, double fighterToFoe) =>
            foeAlive && sameRegion && fighterToFoe <= HelpFoeRadius;

        /// <summary>
        /// Owner 2026-12-14: an enemy target an autonomous bot no longer faces: dead, in another region or beyond the aggro
        /// list's reach. Pure.
        /// </summary>
        public static bool IsStaleEnemyTarget(bool alive, bool sameRegion, double distance) =>
            !alive || !sameRegion || distance > BotBrain.MAX_AGGRO_LIST_DISTANCE;

        /// <summary>
        /// Owner 2026-12-15: an autonomous bot left in the aggro state with nothing to fight goes back to idle/follow, the
        /// exit rule of the aggro state's own think: empty aggro list (after its cleanup), no aggro (a fighting necromancer
        /// servant counts as aggro), no ordered pull, not mesmerized or stunned. Pure.
        /// </summary>
        public static bool LeavesFinishedAggroState(bool inAggroState, bool aggroListEmpty, bool hasAggro,
            bool orderedPull, bool mezzedOrStunned) =>
            inAggroState && aggroListEmpty && !hasAggro && !orderedPull && !mezzedOrStunned;

        private sealed class Engagement { public long Since; }
        private static readonly ConditionalWeakTable<GameBot, Engagement> Engagements = new();

        /// <summary>Pure rule: aggro/auto-attack without real combat counts only for 60 s.</summary>
        public static bool CountsAsFighting(bool inRealCombat, bool engaged, long engagedSince, long now) =>
            inRealCombat || engaged && (engagedSince == 0 || now - engagedSince < StaleEngagementMilliseconds);

        /// <summary>True while this member is in a fight that should matter to its group.</summary>
        public static bool IsFighting(GameBot member, long now)
        {
            if (member == null || !member.IsAlive)
                return false;
            // Owner 2026-12-05: a crew working the engine does not hold the party in combat.
            if (AutonomousSiegeJobs.IsSiegeOperator(member))
                return false;
            bool real = member.InCombat;
            bool engaged = member.IsAttacking || (member.Brain as BotBrain)?.HasAggro == true;
            Engagement engagement = Engagements.GetOrCreateValue(member);
            lock (engagement)
            {
                if (real || !engaged)
                    engagement.Since = 0;
                else if (engagement.Since == 0)
                    engagement.Since = now;
                return CountsAsFighting(real, engaged, engagement.Since, now);
            }
        }

        /// <summary>
        /// Owner 2026-11-11: how long a member engaged with no real blow still gets its party's help. A party waiting to move on goes
        /// to support such a member (the leader walks to it), a little longer than the 60 seconds after which its fight no longer
        /// holds the group (<see cref="StaleEngagementMilliseconds"/>).
        /// </summary>
        public const long HelpEngagementMilliseconds = 120_000;

        /// <summary>Pure rule: real combat, or aggro/auto-attack without a real blow for less than two minutes.</summary>
        public static bool NeedsHelp(bool inRealCombat, bool engaged, long engagedSince, long now) =>
            inRealCombat || engaged && (engagedSince == 0 || now - engagedSince < HelpEngagementMilliseconds);

        /// <summary>True while a comrade's fight is worth going to: see <see cref="NeedsHelp(bool, bool, long, long)"/>.</summary>
        public static bool NeedsHelp(GameBot member, long now)
        {
            if (member == null || !member.IsAlive)
                return false;
            if (AutonomousSiegeJobs.IsSiegeOperator(member))
                return false;
            IsFighting(member, now); // keeps the engagement clock up to date
            bool real = member.InCombat;
            bool engaged = member.IsAttacking || (member.Brain as BotBrain)?.HasAggro == true;
            Engagement engagement = Engagements.GetOrCreateValue(member);
            lock (engagement)
                return NeedsHelp(real, engaged, engagement.Since, now);
        }

        /// <summary>The comrade in a fight (see <see cref="NeedsHelp(GameBot, long)"/>) nearest to this bot, in its region.</summary>
        public static GameBot NearestNeedingHelp(GameBot bot, long now, int radius = HelpRadius) =>
            bot?.Group?.GetMembersInTheGroup().OfType<GameBot>()
                .Where(member => member != bot && member.IsAlive && member.CurrentRegionID == bot.CurrentRegionID &&
                                 bot.IsWithinRadius(member, radius) && NeedsHelp(member, now))
                .OrderBy(member => bot.GetDistanceTo(member))
                .FirstOrDefault();

        /// <summary>A member's fight holds the group when it is near the leader.</summary>
        public static bool HoldsGroup(GameBot member, GameBot leader, long now) =>
            IsFighting(member, now) &&
            (leader == null || member == leader ||
             member.CurrentRegionID == leader.CurrentRegionID && member.IsWithinRadius(leader, HelpRadius));

        public static bool AnyHoldsGroup(IEnumerable<GameBot> members, GameBot leader, long now) =>
            members.Any(member => HoldsGroup(member, leader, now));

        /// <summary>The radius a member uses to support a comrade. Owner 2026-11-02: inside a crowded siege the full help
        /// radius pulled members away from the formation for fights five thousand units off.</summary>
        public const int CompanionSupportRadius = 2_000;

        /// <summary>
        /// Owner 2026-11-02: during a regroup the free members stood still while the rest of the party fought a
        /// few thousand units away, and a regroup cannot close until everyone is free anyway. This finds the nearest
        /// comrade in a fight, whether it is inside the assist radius or beyond it.
        /// </summary>
        public static GameBot ComradeInCombat(GameBot bot, long now, int radius = HelpRadius) =>
            bot?.Group?.GetMembersInTheGroup().OfType<GameBot>()
                .Where(member => member != bot && member.IsAlive && member.CurrentRegionID == bot.CurrentRegionID &&
                                 bot.IsWithinRadius(member, radius) && IsFighting(member, now))
                .OrderBy(member => bot.GetDistanceTo(member))
                .FirstOrDefault();

        /// <summary>A member this close to the one it would help gains nothing by walking: it stays where it is.</summary>
        public const int WalkToHelpMinimumPve = 300;

        /// <summary>
        /// Owner 2026-11-21: whether a member should walk toward a comrade that fights. The assist rule joins a fight whose target is within
        /// <paramref name="assistRadius"/> of the member, and the old walk-over rule (<see cref="MemberToHelp"/>) covers a comrade farther than
        /// that; a comrade within it whose target lies beyond it (a leader that pulls at range, the Thane and the Healer standing behind it:
        /// 710 + 1,425 units) fell between the two and the member stood still ("Defending traveling group", 21 group-member stalls in 80
        /// minutes at Aegir's Landing). Pure.
        /// </summary>
        public static bool NeedsHelpWalkPve(float distanceToMember, float? distanceToTarget, float assistRadius, float helpRadius, float minimum) =>
            distanceToMember <= helpRadius && distanceToMember > minimum &&
            (distanceToMember > assistRadius || distanceToTarget is { } target && target > assistRadius);

        /// <summary>
        /// The nearest fighting member this bot should walk to (<see cref="NeedsHelpWalkPve"/>): beyond its assist range, or fighting a target
        /// that is. For the PvE group handler only; the battlegrounds keep <see cref="MemberToHelp"/>.
        /// </summary>
        public static GameBot MemberToWalkToPve(GameBot bot, long now) =>
            bot?.Group?.GetMembersInTheGroup().OfType<GameBot>()
                .Where(member => member != bot && member.CurrentRegionID == bot.CurrentRegionID && IsFighting(member, now) &&
                                 NeedsHelpWalkPve(bot.GetDistanceTo(member),
                                     member.TargetObject is GameLiving target ? bot.GetDistanceTo(target) : null,
                                     BotBrain.GROUP_DEFENSE_ASSIST_RADIUS, HelpRadius, WalkToHelpMinimumPve))
                .OrderBy(member => bot.GetDistanceTo(member))
                .FirstOrDefault();

        /// <summary>
        /// The nearest fighting member beyond this bot's assist range but within help range,
        /// so a member standing idle in "Defending traveling group" walks over to help.
        /// </summary>
        public static GameBot MemberToHelp(GameBot bot, long now) =>
            bot?.Group?.GetMembersInTheGroup().OfType<GameBot>()
                .Where(member => member != bot && member.CurrentRegionID == bot.CurrentRegionID &&
                                 !bot.IsWithinRadius(member, BotBrain.GROUP_DEFENSE_ASSIST_RADIUS) &&
                                 bot.IsWithinRadius(member, HelpRadius) && IsFighting(member, now))
                .OrderBy(member => bot.GetDistanceTo(member))
                .FirstOrDefault();
    }
}
