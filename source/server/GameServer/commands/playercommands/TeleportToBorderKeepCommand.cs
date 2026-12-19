using System.Collections.Generic;
using System.Linq;
using DOL.Database;

namespace DOL.GS.Commands
{
    [CmdAttribute("&tbk", ePrivLevel.Player, "Teleport to your realm's border keep", "/tbk")]
    public sealed class TeleportToBorderKeepCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public sealed record BorderKeepDestination(string TeleportId, ushort Region, string Name);

        public static BorderKeepDestination BorderKeep(eRealm realm) => realm switch
        {
            eRealm.Albion => new("Castle Sauvage", 1, "Castle Sauvage"),
            eRealm.Midgard => new("Svasud Faste", 100, "Svasud Faste"),
            eRealm.Hibernia => new("Druim Ligen", 200, "Druim Ligen"),
            _ => null,
        };

        public static DbTeleport FindTeleport(BorderKeepDestination destination, IEnumerable<DbTeleport> teleports)
        {
            if (destination == null || teleports == null) return null;
            return teleports.FirstOrDefault(teleport => teleport != null &&
                teleport.TeleportID == destination.TeleportId && teleport.RegionID == destination.Region);
        }

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client?.Player;
            if (player == null) return;
            if (args.Length != 1)
            {
                DisplayMessage(client, "Usage: /tbk (your realm's border keep)");
                return;
            }
            if (!player.IsAlive || player.Steed != null || player.IsOnHorse || AutonomousPlayerPilot.IsActive(player))
            {
                DisplayMessage(client, "You must be alive and off a horse route before using /tbk.");
                return;
            }

            BorderKeepDestination destination = BorderKeep(player.Realm);
            if (destination == null)
            {
                DisplayMessage(client, "Your border keep is not currently available.");
                return;
            }

            DbTeleport teleport = FindTeleport(destination,
                DOLDB<DbTeleport>.SelectObjects(DB.Column("TeleportID").IsEqualTo(destination.TeleportId)));
            if (teleport == null)
            {
                DisplayMessage(client, "Your border keep teleport is not currently available.");
                return;
            }

            PlayerMobNavigator.Stop(player, string.Empty, false);
            if (PlayerCompanionGrind.IsActive(player)) PlayerCompanionGrind.Stop(player, "you used /tbk");
            if (!player.MoveTo((ushort)teleport.RegionID, teleport.X, teleport.Y, teleport.Z, (ushort)teleport.Heading))
            {
                DisplayMessage(client, "Could not teleport to your border keep.");
                return;
            }
            DisplayMessage(client, $"Teleported to {destination.Name}.");
        }
    }
}
