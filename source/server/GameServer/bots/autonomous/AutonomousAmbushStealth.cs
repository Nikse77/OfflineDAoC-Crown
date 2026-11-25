namespace DOL.GS;

/// <summary>
/// Owner 2026-11-25: a stealth class on its own (the ambusher) is in stealth the whole time it is inside any of the six ambush
/// rectangles (<see cref="AutonomousRvrAmbushAreas"/>), also in one it only crosses on its way to the rectangle it was given. Outside the
/// rectangles it plays as before: stealth only on the approach to an enemy (BotRvrAmbush). A fight takes it out of stealth, as always;
/// once the fight is over and it is still inside a rectangle it hides again as soon as the rules of Stealth allow it (nothing in its way,
/// no enemy inside the circle where hiding is impossible, <see cref="CompanionStealth.MayHide"/>).
/// </summary>
public static class AutonomousAmbushStealth
{
    /// <summary>
    /// True for an autonomous RvR bot, alive, with no group, of a stealth class that goes alone, standing in a rectangle. Not while it
    /// rides a stable-master horse (going into stealth gets a bot off its horse, which would leave the ride half done).
    /// </summary>
    public static bool IsAmbusherInside(GameBot bot) =>
        bot is { IsAutonomousWorldBot: true, IsAlive: true, IsOnStableMasterRoute: false, IsOnHorse: false } && bot.Group == null &&
        bot.CharacterClass != null &&
        AutonomousRvrFormation.IsAmbusher(false, (eCharacterClass)bot.CharacterClass.ID) &&
        AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.RvR) &&
        AutonomousRvrAmbushAreas.IsInside(bot.CurrentRegionID, bot.X, bot.Y);

    /// <summary>The bot is hidden and must stay so: the idle rule that takes a bot out of stealth leaves it alone.</summary>
    public static bool Holds(GameBot bot) => bot != null && bot.IsStealthed && IsAmbusherInside(bot);

    /// <summary>Hides an ambusher that stands in a rectangle and is not hidden yet. Called on every think of the bot's brain.</summary>
    public static void Maintain(GameBot bot)
    {
        if (bot == null || bot.IsStealthed || !IsAmbusherInside(bot))
            return;
        if (!CompanionStealth.CanStealth(bot) || !CompanionStealth.MayHide(bot))
            return;
        bot.Stealth(true);
    }
}
