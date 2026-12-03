using System;
using System.Collections.Generic;
using System.Globalization;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute("&seq", ePrivLevel.Player,
        "Manage persistent style and spell sequences with an optional backup style and weapon.",
        "/seq <1-10> | set <n> <style|spell>,... | setid <n> <id|pId|w0|w1>,... | backup <n> <style|clear> | weapon <n> <standard|twohanded|clear> | list | clear <n> | sync | stop")]
    public class SeqCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client?.Player;

            if (player == null)
                return;

            string subcommand = args.Length > 1 ? args[1].ToLowerInvariant() : null;

            if (subcommand == null || subcommand == "help")
            {
                ShowHelp(player);
                return;
            }

            switch (subcommand)
            {
                case "set":
                    SetByName(player, args);
                    return;

                case "setid":
                    SetById(player, args);
                    return;

                case "backup":
                    SetBackup(player, args);
                    return;

                case "weapon":
                    SetWeapon(player, args);
                    return;

                case "list":
                    ShowList(player);
                    return;

                case "clear":
                    Clear(player, args);
                    return;

                case "sync":
                    player.StyleSequence.SendSync();
                    return;

                case "stop":
                    if (!player.StyleSequence.Stop("Command /seq stop."))
                        Send(player, "No sequence is running.");
                    return;
            }

            if (int.TryParse(subcommand, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
                Execute(player, number);
            else
                ShowHelp(player);
        }

        private static void SetByName(GamePlayer player, string[] args)
        {
            if (args.Length < 4)
            {
                Send(player, "/seq set <1-10> <style|spell>, ...");
                return;
            }

            if (!TryParseNumber(player, args[2], out int number))
                return;

            string styleList = string.Join(" ", args, 3, args.Length - 3);
            int activeNumber = player.StyleSequence.ActiveNumber;

            if (!player.StyleSequence.SetSequence(number, styleList, out string error))
            {
                Send(player, $"Seq {number}: {error}");
                return;
            }

            if (activeNumber == number)
                player.StyleSequence.Stop("Sequence changed.");

            Send(player, $"Seq {number}: saved.");
            player.StyleSequence.SendSync();
        }

        private static void SetById(GamePlayer player, string[] args)
        {
            if (args.Length < 4)
            {
                Send(player, "/seq setid <1-10> <id|pId|w0|w1>, ...");
                return;
            }

            if (!TryParseNumber(player, args[2], out int number))
                return;

            string idList = string.Join(" ", args, 3, args.Length - 3);
            int activeNumber = player.StyleSequence.ActiveNumber;

            if (!player.StyleSequence.SetSequenceById(number, idList, out string error))
            {
                Send(player, $"Seq {number}: {error}");
                return;
            }

            if (activeNumber == number)
                player.StyleSequence.StopSilently();

            player.StyleSequence.SendSync();
        }

        private static void Clear(GamePlayer player, string[] args)
        {
            if (args.Length < 3)
            {
                Send(player, "/seq clear <1-10>");
                return;
            }

            if (!TryParseNumber(player, args[2], out int number))
                return;

            int activeNumber = player.StyleSequence.ActiveNumber;

            if (!player.StyleSequence.ClearSequence(number, out string error))
            {
                Send(player, $"Seq {number}: {error}");
                return;
            }

            if (activeNumber == number)
                player.StyleSequence.Stop("Sequence cleared.");

            Send(player, $"Seq {number}: cleared.");
            player.StyleSequence.SendSync();
        }

        private static void SetBackup(GamePlayer player, string[] args)
        {
            if (args.Length < 4)
            {
                Send(player, "/seq backup <1-10> <style|clear>");
                return;
            }

            if (!TryParseNumber(player, args[2], out int number))
                return;

            int activeNumber = player.StyleSequence.ActiveNumber;
            bool changed;
            string error;

            if (args.Length == 4 && args[3].Equals("clear", StringComparison.OrdinalIgnoreCase))
            {
                changed = player.StyleSequence.ClearBackup(number, out error);
            }
            else
            {
                string styleName = string.Join(" ", args, 3, args.Length - 3);
                changed = player.StyleSequence.SetBackup(number, styleName, out error);
            }

            if (!changed)
            {
                Send(player, $"Seq {number}: {error}");
                return;
            }

            if (activeNumber == number)
                player.StyleSequence.Stop("Sequence changed.");

            Send(player, $"Seq {number}: saved.");
            player.StyleSequence.SendSync();
        }

        private static void SetWeapon(GamePlayer player, string[] args)
        {
            if (args.Length != 4)
            {
                Send(player, "/seq weapon <1-10> <standard|twohanded|clear>");
                return;
            }

            if (!TryParseNumber(player, args[2], out int number))
                return;

            eActiveWeaponSlot? weapon;

            if (args[3].Equals("clear", StringComparison.OrdinalIgnoreCase))
                weapon = null;
            else if (args[3].Equals("standard", StringComparison.OrdinalIgnoreCase))
                weapon = eActiveWeaponSlot.Standard;
            else if (args[3].Equals("twohanded", StringComparison.OrdinalIgnoreCase))
                weapon = eActiveWeaponSlot.TwoHanded;
            else
            {
                Send(player, "/seq weapon <1-10> <standard|twohanded|clear>");
                return;
            }

            int activeNumber = player.StyleSequence.ActiveNumber;

            if (!player.StyleSequence.SetWeapon(number, weapon, out string error))
            {
                Send(player, $"Seq {number}: {error}");
                return;
            }

            if (activeNumber == number)
                player.StyleSequence.Stop("Sequence changed.");

            Send(player, $"Seq {number}: saved.");
            player.StyleSequence.SendSync();
        }

        private static void Execute(GamePlayer player, int number)
        {
            if (!player.StyleSequence.Execute(number, out string error) && !string.IsNullOrEmpty(error))
                Send(player, $"Seq {number}: {error}");
        }

        private static void ShowList(GamePlayer player)
        {
            IReadOnlyList<string> lines = player.StyleSequence.DescribeAll();

            if (lines.Count == 0)
            {
                Send(player, "No sequences defined.");
                return;
            }

            foreach (string line in lines)
                Send(player, line);
        }

        private static void ShowHelp(GamePlayer player)
        {
            Send(player, "Style and spell sequences (optional backup and weapon):");
            Send(player, "/seq <1-10> - start a sequence against your current target.");
            Send(player, "/seq set <1-10> <style|spell>, ... - define by name (max 6 steps).");
            Send(player, "/seq setid <1-10> <id|pId|w0|w1>, ... - define by ID and optional weapon (max 6 steps).");
            Send(player, "/seq backup <1-10> <style> - set the backup style (weapon styles only).");
            Send(player, "/seq backup <1-10> clear - remove the backup style.");
            Send(player, "/seq weapon <1-10> <standard|twohanded|clear> - set or remove the sequence weapon.");
            Send(player, "/seq list - list your sequences.");
            Send(player, "/seq clear <1-10> - clear a sequence.");
            Send(player, "/seq sync - resend the @@SEQ line.");
            Send(player, "/seq stop - stop the active sequence.");
        }

        private static bool TryParseNumber(GamePlayer player, string text, out int number)
        {
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number) ||
                number < 1 || number > PlayerStyleSequence.MaxSequences)
            {
                Send(player, $"Sequence number must be between 1 and {PlayerStyleSequence.MaxSequences}.");
                return false;
            }

            return true;
        }

        private static void Send(GamePlayer player, string message)
        {
            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
