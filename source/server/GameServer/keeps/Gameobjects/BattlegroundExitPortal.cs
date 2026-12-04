using DOL.GS.PacketHandler;

namespace DOL.GS.Keeps
{
    /// <summary>
    /// Owner 2026-12-04: the client has no ZONEJUMP rows for Cathal Valley (zone 165), so a
    /// ZonePoint row can never be triggered there. The way out is this clickable object in
    /// each portal keep. It belongs to the keep's realm and sends that realm's players to the
    /// same border-keep destination the classic battleground exits use.
    /// </summary>
    public class BattlegroundExitPortal : GameStaticItem
    {
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            if (player.Realm != Realm)
            {
                player.Out.SendMessage("This portal is attuned to another realm.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            GameLocation exit = BattlegroundBrackets.ExitDestination(BattlegroundBrackets.ForRegion(CurrentRegionID), player.Realm);
            if (exit == null)
                return false;

            player.MoveTo(exit.RegionID, exit.X, exit.Y, exit.Z, exit.Heading);
            return true;
        }
    }
}
