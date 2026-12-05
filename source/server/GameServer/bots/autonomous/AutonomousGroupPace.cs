using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace DOL.GS
{
    /// <summary>
    /// Group travel pace. Bots never slow down on their own: the leader moves at full speed.
    /// A member behind its formation slot runs a flat 20% faster until it is back (owner 2026-12-05), so the
    /// party moves as one unit. The compact thresholds (600/300) are the patrol method used by every autonomous group
    /// (PvE, RvR and battleground); the wide thresholds (1,500/900) remain for the region-crossing checks.
    /// </summary>
    public static class AutonomousGroupPace
    {
        public const int CohesionRadius = 500;
        public const int TrailRadius = 1500;
        // Once stopped for a far member, the leader goes again when everyone is within this.
        public const int ResumeRadius = 900;

        public enum Decision { FullSpeed, Wait }

        /// <summary>Owner 2026-11-01: an RvR group travels compact. Its leader waits when a member is this far behind
        /// (owner: "facciamo che il leader aspetta a 600").</summary>
        public const int CompactTrailRadius = 600;
        /// <summary>...and goes on when every member is back within this, which keeps it from stopping and starting
        /// at every step.</summary>
        public const int CompactResumeRadius = 300;

        /// <summary>
        /// Owner 2026-11-14: the distance beyond which a member that does not move counts as stalled (AutonomousGroupMemberStall) and
        /// is brought to its leader. For a compact group it is the resume radius: a waiting leader goes on only when every member is
        /// within it, so a member stuck between 300 and 600 units (a Friar against the north wall of the Albion portal keep in Odin's
        /// Gate) held its leader for good and was never brought.
        /// </summary>
        public static int StallRadius(bool compact) => compact ? CompactResumeRadius : CohesionRadius;

        /// <summary>
        /// Owner 2026-11-02: "se un membro del gruppo entra in combat tutto il gruppo si ferma, il leader riparte
        /// solo quando tutto il gruppo è fuori combat". Combat outranks distance: while any member is fighting the
        /// party holds, and the resume radius keeps it from leaving before the freed members are back in formation.
        /// </summary>
        public static Decision Decide(float farthestMember, bool waiting, bool compact = false, bool partyFighting = false)
        {
            if (partyFighting) return Decision.Wait;
            int trail = compact ? CompactTrailRadius : TrailRadius;
            int resume = compact ? CompactResumeRadius : ResumeRadius;
            return farthestMember <= (waiting ? resume : trail) ? Decision.FullSpeed : Decision.Wait;
        }

        /// <summary>
        /// Owner 2026-12-05: a member that has fallen behind its leader runs a flat 20% faster until it is back, so the
        /// 600/300 hold triggers less often. No ramp: the bonus is either on or off.
        /// </summary>
        public const float MemberCatchUpFactor = 1.20f;

        /// <summary>
        /// The member counts as behind beyond this distance from its formation slot around the leader's current position
        /// (not the slot ahead of a walking leader that the follow aims at: chasing that point always reads as behind).
        /// </summary>
        public const float MemberCatchUpDistance = 150f;

        /// <summary>
        /// A member's live follow of its group leader. <see cref="Serial"/> is the mover's order serial of the movement
        /// order the follow issued: any other order (a route, a fight, a stop) changes the serial and the bonus ends at
        /// once. <see cref="Pending"/> covers the follow's own order while it is being issued. A record whose
        /// <see cref="Leader"/> is null is an ended follow; it is kept so the mover still re-clamps a boosted speed.
        /// </summary>
        private sealed class Chase
        {
            public GameBot Leader;
            public Vector3 Offset;
            public long Serial = -1;
            public bool Pending;
        }

        private static readonly ConditionalWeakTable<GameBot, Chase> Chases = new();

        /// <summary>
        /// Called by the member's follow turn before it issues its movement order: the member follows
        /// <paramref name="leader"/> at <paramref name="offset"/> from the leader's position.
        /// </summary>
        public static void BeginMemberChase(GameBot member, GameBot leader, Vector3 offset)
        {
            if (member == null) return;
            if (leader == null || leader == member)
            {
                EndMemberChase(member);
                return;
            }
            Chase chase = Chases.GetOrCreateValue(member);
            if (chase.Leader != leader) chase.Serial = -1;
            chase.Leader = leader;
            chase.Offset = offset;
            chase.Pending = true;
        }

        /// <summary>
        /// Called after the follow turn: <paramref name="newOrder"/> when the follow issued a movement order this turn
        /// (its serial is taken); otherwise the serial of the last follow order is kept, so a member walking an order
        /// that another task gave gets no bonus.
        /// </summary>
        public static void ConfirmMemberChase(GameBot member, bool newOrder)
        {
            if (member == null || !Chases.TryGetValue(member, out Chase chase) || !chase.Pending) return;
            chase.Pending = false;
            if (newOrder)
                chase.Serial = (member.movementComponent as NpcMovementComponent)?.OrderSerial ?? -1;
        }

        /// <summary>The member no longer follows its leader: the bonus ends at once.</summary>
        public static void EndMemberChase(GameBot member)
        {
            if (member == null || !Chases.TryGetValue(member, out Chase chase)) return;
            chase.Leader = null;
            chase.Serial = -1;
            chase.Pending = false;
        }

        /// <summary>A formation follow released by another order; the follow's own order in progress is kept.</summary>
        public static void EndMemberChaseUnlessPending(GameBot member)
        {
            if (member != null && Chases.TryGetValue(member, out Chase chase) && !chase.Pending)
                EndMemberChase(member);
        }

        /// <summary>For the mover: this bot has (or had) a member follow, so its speed is re-checked while it walks.</summary>
        public static bool HasMemberChase(GameBot bot) => bot != null && Chases.TryGetValue(bot, out _);

        /// <summary>Pure: any of these stops the member from following its leader, so no bonus.</summary>
        public static bool MemberCatchUpBlocked(bool alive, bool inCombat, bool attacking, bool casting, bool stableRoute,
            bool leaderAlive, bool sameRegion, bool sameGroup, bool isGroupLeader, bool siegeOperator) =>
            !alive || inCombat || attacking || casting || stableRoute || !leaderAlive || !sameRegion || !sameGroup ||
            isGroupLeader || siegeOperator;

        /// <summary>Pure: the speed factor of a member: flat 20% while it follows, is not blocked and is behind.</summary>
        public static float MemberSpeedFactor(bool following, bool blocked, float distanceToSlot) =>
            following && !blocked && distanceToSlot > MemberCatchUpDistance ? MemberCatchUpFactor : 1f;

        /// <summary>
        /// Applied by the NPC movement component to every speed it uses; never below the normal speed. Evaluated live, with
        /// no lasting time: the bonus is off as soon as any condition fails.
        /// </summary>
        public static short Apply(GameBot bot, short speed)
        {
            if (bot == null || speed <= 0 || !Chases.TryGetValue(bot, out Chase chase) || chase.Leader is not { } leader)
                return speed;
            bool following = chase.Pending ||
                             bot.movementComponent is NpcMovementComponent mover && mover.OrderSerial == chase.Serial;
            if (!following) return speed;
            Vector3 slot = new Vector3(leader.X, leader.Y, leader.Z) + chase.Offset;
            float distance = Vector3.Distance(new Vector3(bot.X, bot.Y, bot.Z), slot);
            if (distance <= MemberCatchUpDistance) return speed;
            bool blocked = MemberCatchUpBlocked(bot.IsAlive, bot.InCombat, bot.IsAttacking, bot.IsCasting,
                bot.IsOnStableMasterRoute, leader.IsAlive, leader.CurrentRegionID == bot.CurrentRegionID,
                bot.Group != null && bot.Group == leader.Group, bot.Group?.LivingLeader == bot, false);
            // The siege check walks the bot's engines: last, only when everything else allows the bonus.
            if (blocked || AutonomousSiegeJobs.IsSiegeOperator(bot)) return speed;
            return (short)Math.Min(short.MaxValue,
                (int)Math.Round(speed * MemberSpeedFactor(true, false, distance)));
        }
    }
}
