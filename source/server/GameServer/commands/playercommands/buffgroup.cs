namespace DOL.GS.Commands
{
    [CmdAttribute("&buffgroup", ePrivLevel.Player,
        "Cast the stat and armor buffs your group lacks (base and spec) on every member in range.",
        "/buffgroup")]
    public class BuffGroupCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client?.Player;

            if (player == null || IsSpammingCommand(player, "buffgroup"))
                return;

            player.GroupBuffing.Start();
        }
    }
}
