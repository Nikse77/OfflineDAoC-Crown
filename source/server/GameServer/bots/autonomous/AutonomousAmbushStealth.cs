namespace DOL.GS;

/// <summary>
/// Owner 2026-11-25: a stealth class on its own (the ambusher) is in stealth the whole time it is inside any of the six ambush
/// rectangles (<see cref="AutonomousRvrAmbushAreas"/>), also in one it only crosses on its way to the rectangle it was given. Outside the
/// rectangles it plays as before: stealth only on the approach to an enemy (BotRvrAmbush). A fight takes it out of stealth, as always;
/// once the fight is over and it is still inside a rectangle it hides again as soon as the rules of Stealth allow it (nothing in its way,
/// no enemy inside the circle where hiding is impossible, <see cref="CompanionStealth.MayHide"/>). The pet rule covers a solo stealth class
/// on an RvR or battleground task.
/// Owner 2026-11-25: while it is hidden it keeps no pet (the Hunter's pet does not stealth and would give the ambush away); the pet is
/// summoned again as soon as the attack breaks the stealth.
/// </summary>
public static class AutonomousAmbushStealth
{
    /// <summary>True for an autonomous bot with no group, of a stealth class that goes alone, on an RvR or battleground task.</summary>
    public static bool IsAmbusher(GameBot bot) =>
        bot is { IsAutonomousWorldBot: true, IsAlive: true } && bot.Group == null && bot.CharacterClass != null &&
        AutonomousRvrFormation.IsAmbusher(false, (eCharacterClass)bot.CharacterClass.ID) &&
        (AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.RvR) ||
         AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.Battleground));

    /// <summary>
    /// True for an ambusher alive, on foot, standing in a rectangle. Not while it rides a stable-master horse (going into stealth gets a
    /// bot off its horse, which would leave the ride half done).
    /// </summary>
    public static bool IsAmbusherInside(GameBot bot) =>
        bot is { IsOnStableMasterRoute: false, IsOnHorse: false } && IsAmbusher(bot) &&
        AutonomousRvrAmbushAreas.IsInside(bot.CurrentRegionID, bot.X, bot.Y);

    /// <summary>The bot is hidden and must stay so: the idle rule that takes a bot out of stealth leaves it alone.</summary>
    public static bool Holds(GameBot bot) => bot != null && bot.IsStealthed && IsAmbusherInside(bot);

    /// <summary>An ambusher does not summon its pet while it is hidden; the pet would be visible beside it. Pure.</summary>
    public static bool MaySummonPet(bool ambusher, bool stealthed) => !ambusher || !stealthed;

    /// <summary>Releases the pet of an ambusher that is hidden (or about to hide): the pet does not stealth with it.</summary>
    public static void ReleasePet(GameBot bot)
    {
        if (bot != null && IsAmbusher(bot) && bot.ControlledBrain?.Body != null)
            bot.CommandNpcRelease();
    }

    /// <summary>Hides an ambusher that stands in a rectangle and is not hidden yet, and keeps its pet out of sight. Called on every think.</summary>
    public static void Maintain(GameBot bot)
    {
        if (bot == null || !IsAmbusher(bot))
            return;
        if (bot.IsStealthed)
        {
            ReleasePet(bot);
            return;
        }
        if (!IsAmbusherInside(bot))
            return;
        if (!CompanionStealth.CanStealth(bot) || !CompanionStealth.MayHide(bot))
            return;
        bot.Stealth(true);
    }
}
