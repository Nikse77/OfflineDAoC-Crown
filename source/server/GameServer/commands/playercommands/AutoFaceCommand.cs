using System;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-06: a real player's spell or arrow turns the character to the target by itself when the target is not
    /// in front (what /face does by hand). Players only: companions and gamebots are not touched. Server property
    /// <c>auto_face</c>, off by default; the dashboard's Options tab sets it with the server stopped and /autoface changes it in game.
    /// </summary>
    public static class AutoFace
    {
        [ServerProperties.ServerProperty("controls_automation", "auto_face",
            "A player's spells and arrows turn the character to the target first when it is not in front. Set in the dashboard Options tab or in game with /autoface.", false)]
        public static bool Enabled;

        private const string Key = "auto_face";
        private const int StopMilliseconds = 300;
        // Owner 2026-11-06: the client keeps its autorun on, so a short stop is followed by running again. The character is held
        // (maximum speed 0) for the whole cast, as it must stand still to cast anyway.
        private const int MaxHoldMilliseconds = 6000;

        /// <summary>
        /// Owner 2026-11-09: /autoface does not apply to instant spells (they are cast on the move and must not stop the character);
        /// only spells with a cast time turn the player.
        /// </summary>
        public static bool AppliesTo(Spell spell) => spell != null && !spell.IsInstantCast;

        /// <summary>Turns the player to the target (as /faceloc does). False when it may not or need not turn.</summary>
        public static bool TryFace(GameLiving caster, GameObject target, int holdMilliseconds = StopMilliseconds)
        {
            if (!Enabled || caster is not GamePlayer player || target == null || target == player ||
                player.IsTurningDisabled || player.CurrentRegionID != target.CurrentRegionID)
                return false;
            // Owner 2026-11-06: like /face, a character that runs stops on the spot. A heading-only packet leaves the client
            // running; the full one (position and heading, as the grind command sends it) stops it where the server has it.
            bool running = player.IsMoving;
            ushort heading = player.GetHeading(target);
            int off = Math.Abs(heading - player.Heading) % 4096;
            // Already facing it and standing still: nothing to send (no needless jump on every cast).
            if (!running && Math.Min(off, 4096 - off) < 40)
                return true;
            player.Heading = heading;
            if (running)
                player.CurrentSpeed = 0;
            player.Out.SendPlayerJump(!running);
            if (running && player.Out is PacketLib168 packets)
            {
                // Owner 2026-11-06: the jump alone does not end the client's autorun. A moment at maximum speed 0 does (it is what a
                // root does); the real speed goes back at once, so the character can run again as soon as the player wants.
                packets.SendMaxSpeedPercent(0);
                _ = new ECSGameTimer(player, _ =>
                {
                    if (player.ObjectState == GameObject.eObjectState.Active)
                        player.Out.SendUpdateMaxSpeed();
                    return 0;
                }, Math.Clamp(holdMilliseconds, StopMilliseconds, MaxHoldMilliseconds));
            }
            return true;
        }

        /// <summary>Changes the setting for the running server and saves it where the dashboard reads it.</summary>
        public static void Set(bool enabled)
        {
            Enabled = enabled;
            foreach (DbServerProperty row in GameServer.Database.SelectAllObjects<DbServerProperty>())
            {
                if (!row.Key.Equals(Key, StringComparison.OrdinalIgnoreCase)) continue;
                row.Value = enabled ? "True" : "False";
                GameServer.Database.SaveObject(row);
                return;
            }
        }
    }
}

namespace DOL.GS.Commands
{
    [CmdAttribute("&autoface", ePrivLevel.Player,
        "Your spells and arrows turn you to the target first when it is not in front",
        "/autoface", "/autoface on", "/autoface off")]
    public sealed class AutoFaceCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;
            if (args.Length == 2 && args[1].Equals("on", StringComparison.OrdinalIgnoreCase))
                AutoFace.Set(true);
            else if (args.Length == 2 && args[1].Equals("off", StringComparison.OrdinalIgnoreCase))
                AutoFace.Set(false);
            else if (args.Length != 1)
            {
                DisplayMessage(client, "Use /autoface, /autoface on or /autoface off.");
                return;
            }

            DisplayMessage(client, AutoFace.Enabled
                ? "Auto face is on: your spells and arrows turn you to the target first. /autoface off turns it off."
                : "Auto face is off. /autoface on makes your spells and arrows turn you to the target first.");
        }
    }
}
