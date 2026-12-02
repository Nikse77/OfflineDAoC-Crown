namespace DOL.GS;

/// <summary>Owner 2026-12-02: which bots accept a player's duel. Companion bots obey their owner;
/// a companion may also accept while the group holds exactly the player and that companion.
/// No bot accepts in RvR, battlegrounds or sieges. Autonomous bots also accept only while idle
/// and solo, so the duel never pulls them away from a realm objective. Both must be at full
/// health and out of combat.</summary>
public static class BotDuelEligibility
{
    public static bool CanAccept(GameBot bot, GamePlayer challenger, out string reason)
    {
        reason = string.Empty;

        if (bot == null || challenger == null || !bot.IsAlive || !challenger.IsAlive)
        {
            reason = "dead";
            return false;
        }

        if (bot.Realm != challenger.Realm)
        {
            reason = "realm";
            return false;
        }

        if (bot.Health < bot.MaxHealth)
        {
            reason = "health";
            return false;
        }

        if (bot.InCombat || bot.IsAttacking || bot.IsCasting)
        {
            reason = "combat";
            return false;
        }

        if (bot.Group != null && !IsCompanionDuo(bot, challenger))
        {
            reason = "group";
            return false;
        }

        if (bot.IsMoving)
        {
            reason = "moving";
            return false;
        }

        if (bot.DuelPartner != null)
        {
            reason = "duel";
            return false;
        }

        // Owner 2026-12-02: no duel in RvR, battlegrounds or sieges, for a
        // companion as well as an autonomous bot.
        if (IsForbiddenDuelArea(bot) || IsForbiddenDuelArea(challenger))
        {
            reason = "duty";
            return false;
        }

        if (bot.IsAutonomousWorldBot)
        {
            if (AutonomousObjectiveAssignments.KindFor(bot) is
                eAutonomousObjectiveKind.RvR or eAutonomousObjectiveKind.Battleground)
            {
                reason = "duty";
                return false;
            }

            if (BotSiegeRuntime.Assigned(bot))
            {
                reason = "siege";
                return false;
            }
        }
        else if (bot.Owner != challenger)
        {
            reason = "owner";
            return false;
        }

        return true;
    }

    /// <summary>Pure rule: RvR, battlegrounds and sieges are not duel areas.</summary>
    public static bool IsForbiddenDuelArea(bool regionRvR, bool zoneRvR, bool battleground) =>
        regionRvR || zoneRvR || battleground;

    private static bool IsForbiddenDuelArea(GameLiving living) =>
        living != null &&
        IsForbiddenDuelArea(
            living.CurrentRegion?.IsRvR == true,
            living.CurrentZone?.IsRvR == true,
            BattlegroundBrackets.IsBattlegroundRegion(living.CurrentRegionID));

    /// <summary>Owner 2026-12-02: a player may duel their own companion while the group holds
    /// exactly the player and that companion. Any other group keeps the old refusal.</summary>
    public static bool IsCompanionDuo(bool autonomous, bool ownedByChallenger, bool sameGroup, int groupMembers) =>
        !autonomous && ownedByChallenger && sameGroup && groupMembers == 2;

    public static bool IsCompanionDuo(GameBot bot, GamePlayer challenger)
    {
        if (bot == null || challenger == null)
            return false;

        Group group = challenger.Group;

        return IsCompanionDuo(
            autonomous: bot.IsAutonomousWorldBot,
            ownedByChallenger: bot.Owner == challenger,
            sameGroup: group != null && bot.Group == group &&
                group.IsInTheGroup(bot) && group.IsInTheGroup(challenger),
            groupMembers: group?.MemberCount ?? 0);
    }
}
