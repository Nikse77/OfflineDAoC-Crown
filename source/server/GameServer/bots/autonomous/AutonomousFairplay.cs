using DOL.AI.Brain;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-25 (Fairplay Mode, server property <c>pvp/fairplay_mode</c>, off by default; the dashboard's Options tab sets it with the
/// server stopped, like the other server settings): the bots leave the small fights alone. A party (two or more in a group) ignores a solo
/// player or bot, and a solo ignores a party that is not fighting; a solo may attack a party that is already in combat, and from then on it is
/// fair game for anyone, because it is fighting a party. Players pick their own targets: the mode governs the bots' choice, which is what the
/// server decides for them.
/// </summary>
public static class AutonomousFairplay
{
    [ServerProperties.ServerProperty("pvp", "fairplay_mode",
        "Fairplay mode: parties ignore solo players and bots, solos ignore parties that are not in combat, and a solo that attacks a party in combat may then be attacked by anyone. Set in the dashboard Options tab.", false)]
    public static bool Enabled;

    /// <summary>A party: a living with a group of two or more. A group of one is a solo. Pure.</summary>
    public static bool IsGrouped(bool hasGroup, int memberCount) => hasGroup && memberCount > 1;

    public static bool IsGrouped(GameLiving living) => living?.Group is { } group && IsGrouped(true, group.MemberCount);

    /// <summary>A party with at least one member in a fight (in combat or attacking).</summary>
    public static bool GroupInCombat(Group group)
    {
        if (group == null)
            return false;
        foreach (GameLiving member in group.GetMembersInTheGroup())
            if (member != null && (member.InCombat || member.IsAttacking))
                return true;
        return false;
    }

    /// <summary>A solo that is fighting a party: it is in a fight, and the one it fights (the member that attacked it included) is in a
    /// group of two or more. From that moment the party, and anyone else, may attack it.</summary>
    public static bool FightsAGroup(GameLiving solo)
    {
        if (solo == null || IsGrouped(solo))
            return false;
        if (!solo.InCombat && !solo.IsAttacking)
            return false;
        return solo.TargetObject is GameLiving target && IsGrouped(SubjectOf(target));
    }

    /// <summary>A pet counts as the one who owns it: attacking a pet is attacking its owner, and a pet of a party is a party's pet.</summary>
    public static GameLiving SubjectOf(GameLiving living) =>
        living is GameNPC npc && npc.Brain is IControlledBrain pet && pet.GetLivingOwner() is GameLiving owner && owner != living
            ? owner
            : living;

    /// <summary>
    /// The rule, over plain flags (<paramref name="targetFightsGroup"/>: a solo target that is fighting a party; <paramref
    /// name="targetPartyInCombat"/>: a grouped target whose party is in combat). Pure.
    /// </summary>
    public static bool MayAttack(bool enabled, bool viewerGrouped, bool targetGrouped, bool targetFightsGroup, bool targetPartyInCombat) =>
        !enabled || viewerGrouped == targetGrouped || (viewerGrouped ? targetFightsGroup : targetPartyInCombat);

    /// <summary>
    /// Whether <paramref name="viewer"/> may take <paramref name="target"/> as a target now. Only players and gamebots are covered: a monster,
    /// a guard or a pet is not a party or a solo. Pure enough to call from a target scan (the party checks are skipped unless the two are on
    /// opposite sides of the rule).
    /// </summary>
    public static bool MayAttack(GameLiving viewer, GameLiving target)
    {
        if (!Enabled || viewer == null || target == null)
            return true;
        // A pet stands for its owner: leaving a solo alone means leaving its pet alone too.
        GameLiving subject = SubjectOf(target);
        if (viewer is not (GamePlayer or GameBot) || subject is not (GamePlayer or GameBot))
            return true;
        bool viewerGrouped = IsGrouped(viewer);
        bool targetGrouped = IsGrouped(subject);
        if (viewerGrouped == targetGrouped)
            return true;
        return viewerGrouped ? FightsAGroup(subject) : GroupInCombat(subject.Group);
    }
}
