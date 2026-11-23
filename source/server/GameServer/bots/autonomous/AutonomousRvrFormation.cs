namespace DOL.GS;

/// <summary>
/// Owner 2026-10-31, step 2 of the RvR plan for the level-50 bots: they form groups of eight (with the role rules of
/// AutonomousRvrRoster) whatever they are going to do. A group that cannot be completed starts anyway with seven once
/// somebody has waited for it forty-five minutes. The classes that can turn invisible go alone (to ambush) or fill one attacker place
/// in a group, last and only when no other member can fill it; the Minstrel has the group speed song, so it is a normal group member.
/// Owner 2026-11-23: the minimum is seven (a group of six is no longer formed); a group that falls below seven is dissolved.
/// These rules are for the RvR groups only; the PvE groups keep their own formation.
/// </summary>
public static class AutonomousRvrFormation
{
    public const int FullSize = 8;
    public const int SevenSize = 7;
    public const int SmallestGroup = 7;

    /// <summary>Owner 2026-11-22: at most one stealth class per group, and only in an attacker place.</summary>
    public const int MaxStealthPerGroup = 1;

    /// <summary>Owner 2026-10-31: the wait after which a group of seven is accepted. Owner 2026-11-23: forty-five minutes,
    /// to give an eighth member a long chance to arrive.</summary>
    public const long SevenWaitMilliseconds = 45 * 60_000;

    /// <summary>
    /// How many members the group starts with, the leader included, given the bots that could be in it and how long the one that
    /// waited longest has been waiting: eight when there are eight; seven after forty-five minutes; otherwise 0 (keep waiting):
    /// never fewer than <see cref="SmallestGroup"/>.
    /// </summary>
    /// <summary>A group of this many members is below the minimum and is dissolved.</summary>
    public static bool BelowMinimum(int members) => members < SmallestGroup;

    public static int TargetSize(int candidates, long longestWaitMilliseconds)
    {
        if (candidates >= FullSize)
            return FullSize;
        if (longestWaitMilliseconds >= SevenWaitMilliseconds)
            return candidates >= SevenSize ? SevenSize : 0;
        return 0;
    }

    /// <summary>
    /// A class that goes alone (or fills a group as an attacker): the ones that can turn invisible, except those with the group
    /// speed song, who give the group the priority (the Minstrel).
    /// </summary>
    public static bool IsSoloStealth(eCharacterClass characterClass) =>
        BotRvrAmbush.IsStealthClass(characterClass) && characterClass != eCharacterClass.Minstrel;

    /// <summary>
    /// A bot that ambushes: a stealth class on its own. In a group it is an ordinary attacker; the Minstrel, who has the group speed song,
    /// is never an ambusher (it waits for a group like the others).
    /// </summary>
    public static bool IsAmbusher(bool inGroup, eCharacterClass characterClass) => !inGroup && IsSoloStealth(characterClass);
}
