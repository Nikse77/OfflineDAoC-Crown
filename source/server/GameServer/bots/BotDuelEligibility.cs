namespace DOL.GS;

/// <summary>Owner 2026-12-02: which bots accept a player's duel. Companion bots obey their owner;
/// autonomous bots accept only while idle, solo and outside RvR, battlegrounds and sieges, so the
/// duel never pulls them away from a realm objective. Both must be at full health and out of combat.</summary>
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

        if (bot.Group != null)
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
}
