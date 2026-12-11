using System;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;

namespace DOL.GS.Scripts
{
    /// <summary>
    /// Owner 2026-12-11 (dragon raid plan, C6): the Dragon Raid Herald stands beside the town teleporter of its realm's dragon
    /// raid hub (Yarley's Farm, West Skona, Innis Carthaig), dressed as a guard of the realm. Only the realm's High King may call
    /// the raid on the realm's own dragon through it, with a confirmation; DragonRaid.Start answers. It cannot be attacked and has
    /// no AI. The rows are added by tools/claude-version/add_dragon_raid_heralds.py at the owner's coordinates.
    /// </summary>
    public class DragonRaidHerald : GameNPC
    {
        public const string ConfirmPrefix = "Call the raid on ";

        public override bool IsAttackable => false;

        public override bool AddToWorld()
        {
            Flags |= eFlags.PEACE;
            SetOwnBrain(new BlankBrain());
            return base.AddToWorld();
        }

        /// <summary>Who the herald answers: nobody of another realm; anyone else hears whether they may call. Pure.</summary>
        public static string Greeting(bool sameRealm, bool highKing) =>
            !sameRealm ? null
            : highKing ? null
            : "Only the High King may call a dragon raid.";

        /// <summary>What the herald tells the High King about the realm's dragon: the offer, or why no raid can be called. Pure.</summary>
        public static string Offer(string dragon, bool alive) =>
            alive
                ? $"[{dragon}] awaits in its lair. Shall our army hunt it, my liege?\n\n[{ConfirmPrefix}{dragon}]"
                : NotInLair(dragon);

        /// <summary>The dragon is dead (respawning): no raid. Pure.</summary>
        public static string NotInLair(string dragon) => $"{dragon} is not in its lair. No raid can be called now.";

        /// <summary>What a whisper (a click on the window) asks: the confirmation, the offer again, or nothing of the herald's. Pure.</summary>
        public static (bool Ours, bool Confirmed) ReadChoice(string text, string dragon)
        {
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrEmpty(dragon))
                return (false, false);
            if (string.Equals(text, ConfirmPrefix + dragon, StringComparison.OrdinalIgnoreCase))
                return (true, true);
            return (string.Equals(text, dragon, StringComparison.OrdinalIgnoreCase), false);
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player) || player == null)
                return false;
            return Answer(player);
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text) || source is not GamePlayer player || player.Realm != Realm)
                return false;
            if (!IsHighKing(player))
                return Answer(player);
            string dragon = DragonRaid.DragonName(Realm);
            (bool ours, bool confirmed) = ReadChoice(text, dragon);
            if (!ours)
                return false;
            if (!confirmed)
                return Answer(player);
            DragonRaid.Start(Realm, player.Name, out string reason);
            Reply(player, reason);
            return true;
        }

        private bool Answer(GamePlayer player)
        {
            bool highKing = IsHighKing(player);
            string greeting = Greeting(player.Realm == Realm, highKing);
            if (player.Realm != Realm)
                return false;
            if (!highKing)
            {
                Reply(player, greeting);
                return true;
            }
            string dragon = DragonRaid.DragonName(Realm);
            if (dragon == null)
                return false;
            Reply(player, Offer(dragon, DragonRaid.FindDragon(Realm) != null));
            return true;
        }

        private static bool IsHighKing(GamePlayer player) => ReferenceEquals(RealmCrownTracker.Current?.HighKing(player.Realm), player);

        private static void Reply(GamePlayer player, string text) =>
            player.Out.SendMessage(text, eChatType.CT_System, eChatLoc.CL_PopupWindow);
    }
}
