using System;
using System.Collections.Concurrent;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-01: an RvR group begins with a patrol; after that it may retake or conquer a keep, join a defense or
/// hunt, and when that is over it patrols again before it changes objective once more, and so on until its
/// tenure ends. A patrol that was chosen again after the first also lasts as long.
/// Owner 2026-11-10: every patrol lasts a random time between MinimumMilliseconds and MaximumMilliseconds (it was thirty minutes for all).
/// A force with no patrol zone is not held by it (see AutonomousRvrEventLayer.PatrolHolds).
/// Owner 2026-11-01: a patrol may be interrupted to defend (the realm's own keep under assault, a defense response already running), never
/// to attack: an assault or a hunt waits for the patrol to run out.
/// </summary>
public static class AutonomousRvrPatrolLock
{
    /// <summary>
    /// Owner 2026-11-10: the patrol is no longer thirty minutes for everybody. Every patrol of a force lasts a random time between
    /// these two, drawn when it begins, so groups formed together are not free together and sieges do not start in step.
    /// </summary>
    public const long MinimumMilliseconds = 20 * 60_000;
    public const long MaximumMilliseconds = 45 * 60_000;
    private static readonly ConcurrentDictionary<string, long> Until = new();

    /// <summary>The draw in [0, 1) that sets the length of a patrol; tests replace it.</summary>
    public static Func<double> Roll = () => Random.Shared.NextDouble();

    public static long DrawMilliseconds() =>
        MinimumMilliseconds + (long)(Math.Clamp(Roll(), 0d, 1d) * (MaximumMilliseconds - MinimumMilliseconds));

    /// <summary>The force starts a patrol now (the group has just assembled, or its siege is over).</summary>
    public static void Begin(string forceId, long nowTick)
    {
        if (!string.IsNullOrEmpty(forceId)) Until[forceId] = nowTick + DrawMilliseconds();
    }

    /// <summary>True while the force must patrol; a force never seen before starts its patrol now.</summary>
    public static bool Holds(string forceId, long nowTick)
    {
        if (string.IsNullOrEmpty(forceId)) return false;
        if (!Until.TryGetValue(forceId, out long until))
        {
            Until[forceId] = nowTick + DrawMilliseconds();
            return true;
        }
        return nowTick < until;
    }

    /// <summary>The patrol is over and the force is free to choose another objective.</summary>
    public static bool Expired(string forceId, long nowTick) =>
        !string.IsNullOrEmpty(forceId) && Until.TryGetValue(forceId, out long until) && until <= nowTick;

    /// <summary>The force chose after its patrol: an event ends the lock (a new one starts when the event is over), a patrol renews it.</summary>
    public static void ChoiceMade(string forceId, long nowTick, bool sharedEvent)
    {
        if (sharedEvent) Release(forceId);
        else Begin(forceId, nowTick);
    }

    public static void Release(string forceId)
    {
        if (!string.IsNullOrEmpty(forceId)) Until.TryRemove(forceId, out _);
    }

    public static void Clear() => Until.Clear();
}
