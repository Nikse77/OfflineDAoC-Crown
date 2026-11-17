namespace DOL.GS.Commands
{
    // Owner 2026-11-15: like /level50, for any level: /setlevel 12.
    [Cmd("&setlevel", ePrivLevel.Player, "Takes your character to the level you name at once", "/setlevel <level 1-50>")]
    public class SetLevelCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public const int MaxLevel = 50;

        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2 || !TryParseLevel(args[1], out int level))
            {
                DisplayMessage(client, $"Use /setlevel <level 1-{MaxLevel}>.");
                return;
            }

            DisplayMessage(client, Raise(client.Player, level));
        }

        /// <summary>The level a character may be taken to: a base class that has not advanced stops at 5. Pure.</summary>
        public const int BaseClassLevel = 5;

        public static int TargetLevel(int requested, bool baseClass) => baseClass ? System.Math.Min(requested, BaseClassLevel) : requested;

        public static bool TryParseLevel(string text, out int level) =>
            int.TryParse(text, out level) && level >= 1 && level <= MaxLevel;

        /// <summary>
        /// The same road as the GM command: the level-up grants the skill points of every level passed. It only raises a level.
        /// Returns the message for the player.
        /// </summary>
        public static string Raise(GamePlayer player, int level)
        {
            // Owner 2026-11-17: a base class stops at level 5 until its trainer promotes it, as in the normal game; a base class that is
            // taken past 5 gets no attribute points (it has no stats to raise) and the promotion does not give them back.
            int requested = level;
            level = TargetLevel(level, player.IsBaseClass);
            if (player.Level >= level)
                return requested > level
                    ? $"Your class has not advanced yet: it stops at level {level}. Visit your trainer to advance it, then use /setlevel again."
                    : $"You are already level {player.Level}: this command only raises your level.";

            player.Level = (byte)level;
            long floor = player.GetExperienceNeededForLevel(level);
            if (player.Experience < floor)
                player.Experience = floor;
            player.Out.SendUpdatePoints();
            player.SaveIntoDatabase();
            return requested > level
                ? $"You are now level {level}: your class has not advanced yet. Visit your trainer to advance it, then use /setlevel {requested}."
                : $"You are now level {level}. Visit your trainer to advance your class and train your skills.";
        }
    }
}
