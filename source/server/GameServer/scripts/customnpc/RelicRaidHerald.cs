using System;
using System.Linq;
using DOL.GS.PacketHandler;

namespace DOL.GS.Scripts
{
    /// <summary>
    /// Owner 2026-12-07 (relic raid plan, C7): the Relic Raid Herald stands beside the porter of its realm's portal keep in
    /// each enemy frontier. Only the realm's High King may call a relic raid through it: the herald lists the relics mounted
    /// in that frontier, says which can be taken and why not, and asks to confirm before RelicRaid.Start is called.
    /// The rows are added by tools/claude-version/add_relic_raid_heralds.py (copies of the porters).
    /// </summary>
    public class RelicRaidHerald : GameNPC
    {
        public const string ConfirmPrefix = "Call the raid on ";

        public override bool AddToWorld()
        {
            Flags |= eFlags.PEACE;
            return base.AddToWorld();
        }

        /// <summary>Who the herald answers: nobody of another realm; anyone else hears whether they may call. Pure.</summary>
        public static string Greeting(bool sameRealm, bool highKing) =>
            !sameRealm ? null
            : highKing ? "Which relic shall our army take, my liege?"
            : "Only the High King may call a relic raid.";

        /// <summary>One relic of the list: its name to click, its type, and whether it can be taken (and why not). Pure.</summary>
        public static string RelicLine(string name, eRelicType type, bool takeable, string reason) =>
            takeable ? $"[{name}] - {type} - takeable" : $"[{name}] - {type} - not takeable: {reason}";

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player) || player == null)
                return false;
            bool highKing = IsHighKing(player);
            string greeting = Greeting(player.Realm == Realm, highKing);
            if (greeting == null)
                return false;
            if (!highKing)
            {
                Reply(player, greeting);
                return true;
            }
            GameRelic[] relics = FrontierRelics();
            Reply(player, relics.Length == 0
                ? "No relic is mounted in this frontier."
                : greeting + "\n\n" + string.Join("\n", relics.Select(relic =>
                    RelicLine(relic.Name, relic.RelicType, RelicRaid.IsTakeable(player.Realm, relic, out string why), why))));
            return true;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text) || source is not GamePlayer player || player.Realm != Realm || string.IsNullOrWhiteSpace(text))
                return false;
            if (!IsHighKing(player))
            {
                Reply(player, Greeting(true, false));
                return true;
            }
            bool confirmed = text.StartsWith(ConfirmPrefix, StringComparison.Ordinal);
            string name = confirmed ? text.Substring(ConfirmPrefix.Length) : text;
            GameRelic relic = FrontierRelics().FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
            if (relic == null)
                return false;
            if (!RelicRaid.IsTakeable(player.Realm, relic, out string reason))
            {
                Reply(player, reason);
                return true;
            }
            if (!confirmed)
            {
                Reply(player, $"Call a relic raid on {relic.Name}? Our army will gather here under the King.\n\n[{ConfirmPrefix}{relic.Name}]");
                return true;
            }
            RelicRaid.Start(player.Realm, relic, player.Name, out reason);
            Reply(player, reason);
            return true;
        }

        private GameRelic[] FrontierRelics() => RelicMgr.GetRelics()
            .Where(relic => relic.IsMounted && relic.CurrentRelicPad?.CurrentRegionID == CurrentRegionID)
            .OrderBy(relic => relic.Name, StringComparer.Ordinal).ToArray();

        private static bool IsHighKing(GamePlayer player) => ReferenceEquals(RealmCrownTracker.Current?.HighKing(player.Realm), player);

        private static void Reply(GamePlayer player, string text) =>
            player.Out.SendMessage(text, eChatType.CT_System, eChatLoc.CL_PopupWindow);
    }
}
