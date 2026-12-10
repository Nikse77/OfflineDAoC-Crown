using System;

namespace DOL.GS.Commands
{
    /// <summary>
    /// Owner 2026-11-17: shows what a bot of any realm is doing, for the target or by name.
    /// </summary>
    [CmdAttribute("&checkbot", ePrivLevel.Player, "Show what a bot is doing (your target, or the bot with this name)",
        "/checkbot", "/checkbot <name>")]
    public sealed class CheckBotCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client?.Player;
            if (player == null || IsSpammingCommand(player, "checkbot"))
                return;

            GameBot bot;
            if (args.Length > 1)
            {
                string name = string.Join(' ', args, 1, args.Length - 1).Trim();
                bot = AutonomousBotRegistry.TryGetByName(name, out GameBot found) ? found : BotManager.GetBotByName(player, name);
                if (bot == null)
                {
                    DisplayMessage(client, $"No bot named \"{name}\" is in the world.");
                    return;
                }
            }
            else
            {
                bot = player.TargetObject as GameBot;
                if (bot == null)
                {
                    DisplayMessage(client, "Select a bot or use /checkbot <name>.");
                    return;
                }
            }

            string caption = $"[{bot.Name} check]";
            var full = AutonomousBotCheck.Describe(bot);
            var clientLines = AutonomousBotCheck.FitForClient(AutonomousBotCheck.DescribeForClient(bot), caption);
            client.Out.SendCustomTextWindow(caption, clientLines);
            AutonomousBotCheckHistory.Record(bot, full);
        }
    }
}
