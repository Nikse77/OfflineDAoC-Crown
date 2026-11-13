namespace DOL.GS.Commands
{
    // Owner 2026-11-13: a one-word shortcut to level 50 (the old /level only gave level 20, at a trainer, with a level 50 on the account).
    [Cmd("&level50", ePrivLevel.Player, "Takes your character to level 50 at once", "/level50")]
    public class Level50CommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public const int TargetLevel = 50;

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;

            if (player.Level >= TargetLevel)
            {
                DisplayMessage(client, $"You are already level {TargetLevel}.");
                return;
            }

            // The same road as the GM command: the level-up grants the skill points of every level passed.
            player.Level = TargetLevel;
            long floor = player.GetExperienceNeededForLevel(TargetLevel);
            if (player.Experience < floor)
                player.Experience = floor;
            player.Out.SendUpdatePoints();
            player.SaveIntoDatabase();
            DisplayMessage(client, $"You are now level {TargetLevel}. Visit your trainer to advance your class and train your skills.");
        }
    }
}
