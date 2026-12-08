using System.Numerics;

namespace DOL.GS;

/// <summary>
/// A marching army stuck in a fight it cannot finish pushes on. Run 12 (2026-10-15): Midgard's relic army for Dun
/// Dagda fought Hibernian defenders on a ridge in Emain Macha for 40+ minutes without moving (the leader joined every
/// fight of the column, most of the enemies stood 650-1,000 units below and could not be reached, and a fighting leader
/// stays leader). When the leader has moved less than <see cref="StallDistance"/> in <see cref="StallMilliseconds"/>
/// while the leader or the column was fighting, the column marches on for <see cref="PushMilliseconds"/>: the leader
/// drops its fight and walks, the others only fight enemies attacking them directly.
///
/// Owner 2026-11-14: only for a fight that is stuck (targets that cannot be reached and the like). A column that stands
/// for any other reason, such as a leader waiting for the members of its own group, never pushes: the push used to leave
/// the group's fighter alone 46,000 units behind.
/// </summary>
public static class AutonomousArmyPush
{
    public const float StallDistance = 2_000f;
    // Owner 2026-11-15: six minutes (it was four; a real fight against another realm's group lasted longer than that and was cut).
    public const long StallMilliseconds = 6 * 60_000;
    public const long PushMilliseconds = 2 * 60_000;
    /// <summary>A pause in the fighting shorter than this does not restart the stall clock.</summary>
    public const long FightGraceMilliseconds = 30_000;

    public struct State
    {
        public Vector2 Anchor;
        public long Since;
        public long PushUntil;
        public long LastFighting;
        /// <summary>The distance to the target at the anchor (UpdateTowardTarget only).</summary>
        public float AnchorToTarget;
        /// <summary>True while UpdateTowardTarget keeps the state. A bot that changes role (a group leader made march leader, or the
        /// reverse) switches rule, and the clock starts anew instead of inheriting the other rule's anchor.</summary>
        public bool TowardTarget;
    }

    /// <summary>
    /// Updates the leader's progress; true while the column is pushing. <paramref name="fighting"/> is true while the leader or
    /// the column near it is in a fight. <paramref name="started"/> is true on the turn a push begins.
    /// </summary>
    public static bool Update(ref State state, Vector2 here, long now, bool fighting, out bool started)
    {
        started = false;
        if (fighting)
            state.LastFighting = now;
        if (state.Since == 0 || state.TowardTarget || Vector2.Distance(here, state.Anchor) > StallDistance ||
            state.LastFighting == 0 || now - state.LastFighting > FightGraceMilliseconds)
        {
            state.TowardTarget = false;
            state.Anchor = here;
            state.Since = now;
        }
        else if (now >= state.PushUntil && now - state.Since >= StallMilliseconds)
        {
            state.PushUntil = now + PushMilliseconds;
            state.Anchor = here;
            state.Since = now;
            started = true;
        }
        return now < state.PushUntil;
    }

    /// <summary>
    /// Owner 2026-12-08 (relic raid on Dun Lamfhota: the column fought Midgard groups that came back from their keep for 20+ minutes
    /// and followed the fight 28,000 units away from the target; the fight moved a few thousand units every few minutes, so
    /// <see cref="Update"/> restarted its clock and never pushed): the same rule for a raid's march leader, with progress measured as
    /// getting <see cref="StallDistance"/> closer to the target instead of moving anywhere. A walk away from the target, such as going
    /// to a fight behind, never restarts the clock.
    /// </summary>
    public static bool UpdateTowardTarget(ref State state, float toTarget, long now, bool fighting, out bool started)
    {
        started = false;
        if (fighting)
            state.LastFighting = now;
        if (state.Since == 0 || !state.TowardTarget || state.AnchorToTarget - toTarget > StallDistance ||
            state.LastFighting == 0 || now - state.LastFighting > FightGraceMilliseconds)
        {
            state.TowardTarget = true;
            state.AnchorToTarget = toTarget;
            state.Since = now;
        }
        else if (now >= state.PushUntil && now - state.Since >= StallMilliseconds)
        {
            state.PushUntil = now + PushMilliseconds;
            state.AnchorToTarget = toTarget;
            state.Since = now;
            started = true;
        }
        return now < state.PushUntil;
    }

    /// <summary>
    /// Owner 2026-11-14: a group of the march stuck in a fight of its own (a member shooting at an enemy nobody can reach, more than
    /// <see cref="AutonomousWorldBotController.ArmyCombatHoldRadius"/> from the march leader, so the army's push never saw it) pushes
    /// on with the same rule; its leader keeps the state. While a push lasts, the bot whose push it is drops its fight; every other
    /// marcher drops only an enemy that is not attacking it. Pure.
    /// </summary>
    public static bool DropsFight(bool armyPushing, bool groupPushing, bool isMarchLeader, bool isGroupLeader, bool enemyAttacksIt) =>
        (armyPushing || groupPushing) &&
        (armyPushing && isMarchLeader || groupPushing && isGroupLeader || !enemyAttacksIt);
}
