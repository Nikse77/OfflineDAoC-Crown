namespace DOL.GS;

public static class AutonomousRvrDefense
{
    public static bool IsCommittedDefender(GameBot bot) => bot?.IsAutonomousWorldBot == true &&
        AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.RvR) &&
        bot.TempProperties.GetProperty<int>("RvrWarbandIntent", -1) == (int)AutonomousRvrEventLayer.Intent.DefendEvent;

    public static bool IsCombatant(GameLiving target) => target is GamePlayer or GameBot ||
        target is GameNPC && AutonomousBotRealmPointRewards.ResolveRootRewardOwner(target) is GamePlayer or GameBot;

    public static bool IsCommittedSiegeFighter(GameBot bot) => bot?.IsAutonomousWorldBot == true &&
        AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.RvR) &&
        (AutonomousRvrEventLayer.Intent)bot.TempProperties.GetProperty<int>("RvrWarbandIntent", -1) is
            AutonomousRvrEventLayer.Intent.DefendEvent or AutonomousRvrEventLayer.Intent.AssaultKeep or
            AutonomousRvrEventLayer.Intent.AssaultRelicKeep;

    public static bool IsRangedDefender(GameBot bot) => bot?.CharacterClass != null &&
        (bot.CharacterClass.ClassType == eClassType.ListCaster ||
         (eCharacterClass)bot.CharacterClass.ID is eCharacterClass.Hunter or eCharacterClass.Ranger or eCharacterClass.Scout or eCharacterClass.Animist);
}
