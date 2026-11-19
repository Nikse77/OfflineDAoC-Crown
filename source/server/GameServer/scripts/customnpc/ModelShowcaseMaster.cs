using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-19: the menu of the two model showcase NPCs. The player is shown the groups (races, or kinds of gear), then
    /// the models of a group a page at a time, and a model is put on show beside the NPC for two minutes (as the reskin NPCs
    /// do) with what a server table needs to use it. The list can be narrowed to the models nothing uses yet, or to a part
    /// of a name. Nothing is written to the database or to the player.
    /// </summary>
    public abstract class ModelShowcaseMaster : GameNPC
    {
        private const string TempView = "ModelShowcaseView";

        private sealed class View
        {
            public string Group;
            public bool UnusedOnly;
            public string Find;
            public int Page;
        }

        private IReadOnlyList<ModelShowcaseCatalog.Entry> m_entries;

        /// <summary>What the master says first.</summary>
        protected abstract string Greeting { get; }

        /// <summary>What the lists are called in the menu ("bodies", "pieces of gear").</summary>
        protected abstract string Noun { get; }

        /// <summary>The whole list, with what the database says about each model. Called once, when the menu is first opened after a server start.</summary>
        protected abstract IReadOnlyList<ModelShowcaseCatalog.Entry> LoadEntries();

        /// <summary>Puts one model on show for the player and says what to write in a table to use it.</summary>
        protected abstract void Show(GamePlayer player, ModelShowcaseCatalog.Entry entry);

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            TurnTo(player, 500);
            var view = new View();
            player.TempProperties.SetProperty(TempView, view);
            SendReply(player, Greeting + "\n\n" + GroupsText(view));
            return true;
        }

        public override bool WhisperReceive(GameLiving source, string str)
        {
            if (!base.WhisperReceive(source, str) || source is not GamePlayer player)
                return false;

            TurnTo(player.X, player.Y);
            View view = player.TempProperties.GetProperty<View>(TempView) ?? new View();
            player.TempProperties.SetProperty(TempView, view);

            string text = (str ?? string.Empty).Trim().ToLowerInvariant();
            if (text == "groups")
            {
                view.Group = null;
                view.Find = null;
                view.Page = 0;
                SendReply(player, GroupsText(view));
                return true;
            }

            if (text == "unused only" || text == "all models")
            {
                view.UnusedOnly = text == "unused only";
                view.Page = 0;
                SendReply(player, view.Group == null && view.Find == null ? GroupsText(view) : PageText(view));
                return true;
            }

            if (text == "next page" || text == "previous page")
            {
                view.Page += text == "next page" ? 1 : -1;
                SendReply(player, PageText(view));
                return true;
            }

            if (text.StartsWith("find ", StringComparison.Ordinal))
            {
                view.Find = text[5..].Trim();
                view.Page = 0;
                SendReply(player, PageText(view));
                return true;
            }

            if (text.StartsWith("show ", StringComparison.Ordinal) && int.TryParse(text.AsSpan(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
            {
                IReadOnlyList<ModelShowcaseCatalog.Entry> list = Current(view);
                if (number < 1 || number > list.Count)
                {
                    SendReply(player, "I do not know that number.");
                    return false;
                }

                Show(player, list[number - 1]);
                return true;
            }

            if (Entries().Any(entry => entry.Group == text))
            {
                view.Group = text;
                view.Find = null;
                view.Page = 0;
                SendReply(player, PageText(view));
                return true;
            }

            return false;
        }

        protected static void SendReply(GamePlayer player, string message) =>
            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_PopupWindow);

        private IReadOnlyList<ModelShowcaseCatalog.Entry> Entries() => m_entries ??= LoadEntries();

        private IReadOnlyList<ModelShowcaseCatalog.Entry> Current(View view) =>
            ModelShowcaseCatalog.Filter(Entries(), view.Group, view.UnusedOnly, view.Find);

        private string GroupsText(View view)
        {
            var text = new StringBuilder();
            text.Append(view.UnusedOnly ? "Showing only the models nothing uses yet.\n" : "Showing every model.\n");
            text.Append("Tell me a group to see its models:\n\n");
            foreach ((string group, int count, int unused) in ModelShowcaseCatalog.Groups(Entries()))
                text.Append($"[{group}] {count} ({unused} not used)\n");
            text.Append('\n');
            text.Append(view.UnusedOnly ? "[all models]" : "[unused only]");
            text.Append("\nWhisper me \"find\" and part of a name to search all the groups, for instance: find sword.");
            return text.ToString();
        }

        private string PageText(View view)
        {
            IReadOnlyList<ModelShowcaseCatalog.Entry> list = Current(view);
            string where = view.Group == null ? "every group" : view.Group;
            if (list.Count == 0)
                return $"No {Noun} in {where}{(view.Find == null ? "" : $" with \"{view.Find}\" in the name")}{(view.UnusedOnly ? " that nothing uses" : "")}.\n\n[groups]";

            var pages = ModelShowcaseCatalog.Pages(list);
            view.Page = Math.Clamp(view.Page, 0, pages.Count - 1);

            var text = new StringBuilder();
            text.Append($"{Capitalized(where)}: {list.Count} {Noun}{(view.UnusedOnly ? " nothing uses" : "")}");
            text.Append(view.Find == null ? "" : $" with \"{view.Find}\"");
            text.Append($" (page {view.Page + 1} of {pages.Count}). Tell me [show N] to see one:\n\n");
            foreach ((int number, ModelShowcaseCatalog.Entry entry) in pages[view.Page])
                text.Append(ModelShowcaseCatalog.LineOf(number, entry));
            text.Append('\n');
            if (view.Page > 0)
                text.Append("[previous page]  ");
            if (view.Page < pages.Count - 1)
                text.Append("[next page]  ");
            text.Append(view.UnusedOnly ? "[all models]  " : "[unused only]  ");
            text.Append("[groups]");
            return text.ToString();
        }

        private static string Capitalized(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    }
}
