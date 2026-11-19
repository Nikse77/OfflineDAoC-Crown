using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    /// <summary>
    /// Owner 2026-11-19: the most wanted in game (the WANTED tab of the dashboards): the ten level 50 players and gamebots on the
    /// longest streaks of deathblows, with what each is worth in bounty points and where it is. Anyone may ask.
    /// </summary>
    [CmdAttribute("&wanted", ePrivLevel.Player, "The ten most wanted: who is on a streak of deathblows, and what killing them pays",
        "/wanted")]
    public class WantedCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            var wanted = WantedList.Current();
            if (wanted.Count == 0)
            {
                client.Out.SendMessage("Nobody is on a streak of " + BountyHunt.StreakThatMakesWanted + " deathblows or more.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            client.Out.SendMessage($"The {wanted.Count} most wanted:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            for (int i = 0; i < wanted.Count; i++)
            {
                WantedEntry entry = wanted[i];
                client.Out.SendMessage(
                    $"{i + 1}. {entry.Name} ({GlobalConstants.RealmToName(entry.Realm)} {entry.ClassName}) - {entry.Streak} deathblows, " +
                    $"{entry.Value:N0} bounty points - {(string.IsNullOrEmpty(entry.Zone) ? "unknown place" : entry.Zone)}" +
                    (entry.Online ? string.Empty : " (offline)"),
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
