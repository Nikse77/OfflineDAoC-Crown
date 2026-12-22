namespace DOL.GS.Commands
{
    [CmdAttribute("&buffgroup", ePrivLevel.Player,
        "Cast the stat and armor buffs your group lacks (base and spec) on every member in range.",
        "/buffgroup [base | spec]")]
    public class BuffGroupCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client?.Player;

            if (player == null || IsSpammingCommand(player, "buffgroup"))
                return;

            if (args.Length > 2 || !GroupBuffPlan.TryParseSet(args.Length > 1 ? args[1] : null, out eGroupBuffSet set))
            {
                DisplaySyntax(client);
                return;
            }

            player.GroupBuffing.Start(set);
        }
    }
}
