using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-01: a party that sets out for its objective moves as one body. The leader waits for the members that
    /// left with it (through <see cref="AutonomousGroupPace"/>), and a member that never left - still at the muster keep,
    /// or in another region - stops holding the party back and is taken out of the group instead.
    ///
    /// The roster is taken once, the first time the party is really on its way, and it is what the waiting logic reads:
    /// without it one member left behind in another region reported an infinite distance and the leader waited for it
    /// forever while the rest of the party stood still.
    /// </summary>
    public static class AutonomousGroupMarchRoster
    {
        /// <summary>A member this close to the leader when the roster is taken was mustered with it and counts as departed.</summary>
        public const int MusterRadius = 600;

        /// <summary>A member that has not joined the march within this time is taken out of the group.</summary>
        public const long GraceMilliseconds = 60_000;

        private sealed class State
        {
            public readonly HashSet<int> Departed = new();
            public long StartedTick;
            public bool Pruned;
        }

        private static readonly ConditionalWeakTable<Group, State> Rosters = new();

        /// <summary>
        /// Takes the roster the first time the party is really on its way - the leader is moving and at least one member
        /// travels with it - then removes the members that never joined. Called from the leader's own turn, so it never
        /// runs during the muster or in a player event.
        /// </summary>
        public static void Note(GameBot leader, bool marching, long now)
        {
            if (leader?.Group == null)
                return;

            if (!marching)
            {
                Rosters.Remove(leader.Group);
                return;
            }

            State state = Rosters.GetOrCreateValue(leader.Group);
            if (state.StartedTick == 0)
            {
                // The party leaves when the leader walks; a leader still gathering has not departed yet.
                if (!leader.IsMoving)
                    return;

                foreach (GameLiving member in leader.Group.GetMembersInTheGroup())
                    if (member is GameBot mate && mate != leader && mate.IsAlive && mate.IsAutonomousWorldBot &&
                        !mate.IsTemporaryGroupHelper && mate.CurrentRegionID == leader.CurrentRegionID &&
                        mate.GetDistanceTo(leader) <= MusterRadius)
                        state.Departed.Add(mate.ObjectID);

                if (state.Departed.Count == 0)
                {
                    Rosters.Remove(leader.Group);
                    return;
                }

                state.Departed.Add(leader.ObjectID);
                state.StartedTick = now;
                return;
            }

            if (state.Pruned || now - state.StartedTick < GraceMilliseconds)
                return;

            state.Pruned = true;
            List<GameBot> left = new();
            foreach (GameLiving member in leader.Group.GetMembersInTheGroup())
                if (member is GameBot mate && mate != leader && mate.IsAutonomousWorldBot &&
                    !mate.IsTemporaryGroupHelper && !state.Departed.Contains(mate.ObjectID))
                    left.Add(mate);

            foreach (GameBot mate in left)
                leader.Group.RemoveMember(mate, retainSingleRemainingMember: true);
        }

        /// <summary>
        /// Whether a member is one the party is waiting for. True while no roster exists, so a party that has not set out
        /// yet keeps its old behaviour.
        /// </summary>
        public static bool IsDeparted(Group group, GameBot member)
        {
            if (group == null || member == null || !Rosters.TryGetValue(group, out State state) || state.StartedTick == 0)
                return true;
            return state.Departed.Contains(member.ObjectID);
        }

        /// <summary>A follower turn refreshes this mark; when it stops arriving the party is no longer marching.</summary>
        public const long FormationMarkMilliseconds = 5_000;

        private sealed class MarchMark
        {
            public long Tick;
        }

        private static readonly ConditionalWeakTable<GameBot, MarchMark> Marching = new();

        /// <summary>Called by the group travel branch for every member that moves in formation toward the objective.</summary>
        public static void MarkMarching(GameBot bot, long now)
        {
            if (bot == null)
                return;
            Marching.GetOrCreateValue(bot).Tick = now;
        }

        /// <summary>
        /// True while the bot walks in a party formation. Used to keep the march from stopping for upkeep: the buffers
        /// fell behind because a cast costs the whole party a halt, and the party walked on without them.
        /// </summary>
        public static bool IsMarching(GameBot bot, long now) =>
            bot != null && Marching.TryGetValue(bot, out MarchMark mark) && now - mark.Tick < FormationMarkMilliseconds;

        private sealed class ArmyMarchMark
        {
            public string TargetId;
            public long Checked;
        }

        private static readonly ConditionalWeakTable<GameBot, ArmyMarchMark> ArmyMarching = new();

        /// <summary>
        /// Owner 2026-12-08: "niente buff tra la partenza e l'arrivo" on every army march (sieges and raids), the speed spell excepted.
        /// Every turn of an army's march outside the target's camp refreshes this mark (leader, group leaders and members alike); the
        /// buff upkeep reads it (BotBrain). The second relic raid on Dun Lamfhota stood five minutes at its first halt because a
        /// Theurgist of the march leader's party recast a bladeturn without end and the party's buff wait ran to its cap.
        /// </summary>
        public static void MarkArmyMarching(GameBot bot, string targetId, long now)
        {
            if (bot == null)
                return;
            ArmyMarchMark mark = ArmyMarching.GetOrCreateValue(bot);
            mark.TargetId = targetId;
            mark.Checked = now;
        }

        /// <summary>The bot reached the target's camp: the march, and its ban on buffs, is over.</summary>
        public static void EndArmyMarching(GameBot bot)
        {
            if (bot != null)
                ArmyMarching.Remove(bot);
        }

        /// <summary>
        /// Owner 2026-12-09: "bisogna disattivare i buff durante le marce degli eserciti anche in caso di eventi che li riattivano
        /// temporaneamente". The mark no longer lapses when the march turns stop for a while (a fight, a help detour, a recovery
        /// beside the leader): it stands until the bot reaches the camp (EndArmyMarching) or is no longer in that army's column,
        /// checked at most once per <see cref="FormationMarkMilliseconds"/>.
        /// </summary>
        public static bool IsArmyMarching(GameBot bot, long now)
        {
            if (bot == null || !ArmyMarching.TryGetValue(bot, out ArmyMarchMark mark))
                return false;
            bool recent = now - mark.Checked < FormationMarkMilliseconds;
            bool stands = ArmyMarkStands(recent, () => AutonomousRvrEventLayer.IsInArmyColumn(mark.TargetId, bot));
            if (!stands)
                ArmyMarching.Remove(bot);
            else if (!recent)
                mark.Checked = now;
            return stands;
        }

        /// <summary>A mark checked recently stands; an older one stands while the bot is still in the army's column. Pure.</summary>
        public static bool ArmyMarkStands(bool checkedRecently, Func<bool> stillInColumn) =>
            checkedRecently || stillInColumn();

        /// <summary>The march runs until the bot is inside the target's camp radius; there the buffs come back. Pure.</summary>
        public static bool OnArmyMarch(float distanceToTarget, int arrivalRadius) => distanceToTarget > arrivalRadius;

        /// <summary>On an army's march only the speed spell is kept up. Pure.</summary>
        public static bool ArmyMarchAllowsBuff(bool armyMarching, bool speedSpell) => !armyMarching || speedSpell;

        /// <summary>
        /// Owner 2026-12-08: "durante le marce degli eserciti i buff speed sono obbligatori". On an army's march an enemy only kept
        /// in the aggro list (up to 6,000 units, unreachable keep guards included) no longer stops the speed: only a real fight
        /// (combat flag or attacking) does. Off the march the aggro list counts as before. Pure.
        /// </summary>
        public static bool FightStopsSpeed(bool armyMarching, bool inCombat, bool hasAggro, bool attacking) =>
            inCombat || attacking || hasAggro && !armyMarching;
    }
}
