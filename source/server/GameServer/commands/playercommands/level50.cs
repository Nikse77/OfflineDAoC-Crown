namespace DOL.GS.Commands
{
    // Owner 2026-11-13: a one-word shortcut to level 50 (the old /level only gave level 20, at a trainer, with a level 50 on the account).
    [Cmd("&level50", ePrivLevel.Player, "Takes your character to level 50 at once", "/level50")]
    public class Level50CommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public const int TargetLevel = 50;

        public void OnCommand(GameClient client, string[] args)
        {
            DisplayMessage(client, SetLevelCommandHandler.Raise(client.Player, TargetLevel));
        }
    }
}
