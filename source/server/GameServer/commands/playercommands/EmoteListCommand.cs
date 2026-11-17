using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    /// <summary>The emotes the server knows (the commands of <see cref="EmoteCommandHandler"/>) and the pages of the /emotelist window.</summary>
    public static class EmoteMenuCatalog
    {
        /// <summary>One packet holds 2,048 bytes; a page stays well under it (the heading and the page links come on top).</summary>
        public const int PageBudgetBytes = 1500;

        private static string[] _names;

        /// <summary>Every emote name, alphabetical, without the leading "&amp;".</summary>
        public static IReadOnlyList<string> Names => _names ??= typeof(EmoteCommandHandler)
            .GetCustomAttributes<CmdAttribute>()
            .Select(attribute => attribute.Cmd.TrimStart('&').ToLowerInvariant())
            .Distinct()
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        /// <summary>The click that makes the character do the emote.</summary>
        public static string EmoteLink(string name) => $"[{name}]";

        /// <summary>The click that should create the client macro "/macro name /name".</summary>
        public static string MacroLink(string name) => $"[/macro {name} /{name}]";

        /// <summary>The text of a link a player clicked, as the server receives it, without the brackets.</summary>
        public static bool TryReadEmote(string text, IReadOnlyList<string> names, out string name, out bool macro)
        {
            name = null;
            macro = false;
            text = text?.Trim().Trim('[', ']').Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(text))
                return false;
            string[] parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1 && names.Contains(parts[0]))
            {
                name = parts[0];
                return true;
            }
            if (parts.Length == 3 && parts[0] == "/macro" && names.Contains(parts[1]) && parts[2] == "/" + parts[1])
            {
                name = parts[1];
                macro = true;
                return true;
            }
            return false;
        }

        /// <summary>Splits the emotes in pages, each one's text no longer than <paramref name="budgetBytes"/> (UTF-8).</summary>
        public static List<string[]> Paginate(IReadOnlyList<string> names, int budgetBytes = PageBudgetBytes)
        {
            List<string[]> pages = new();
            List<string> page = new();
            int bytes = 0;
            foreach (string name in names)
            {
                int lineBytes = Encoding.UTF8.GetByteCount(Line(name)) + 1;
                if (page.Count > 0 && bytes + lineBytes > budgetBytes)
                {
                    pages.Add(page.ToArray());
                    page.Clear();
                    bytes = 0;
                }
                page.Add(name);
                bytes += lineBytes;
            }
            if (page.Count > 0)
                pages.Add(page.ToArray());
            return pages;
        }

        public static string Line(string name) => $"{EmoteLink(name)}   {MacroLink(name)}";

        public static string PageText(IReadOnlyList<string[]> pages, int index)
        {
            index = Math.Clamp(index, 0, Math.Max(0, pages.Count - 1));
            StringBuilder text = new();
            text.Append($"Emotes, page {index + 1} of {pages.Count}. Click a name to do it.\n\n");
            foreach (string name in pages[index])
                text.Append(Line(name)).Append('\n');
            text.Append('\n');
            if (index > 0)
                text.Append("[previous page]   ");
            if (index < pages.Count - 1)
                text.Append("[next page]");
            return text.ToString().TrimEnd();
        }
    }

    /// <summary>
    /// The 1.65 client only turns bracketed popup text into clickable choices when an NPC owns the conversation, so (as /spawn
    /// does) an invisible, short-lived NPC is created for the requesting player alone.
    /// </summary>
    public sealed class EmoteListMenu : GameNPC
    {
        private const string ActiveMenuProperty = "OfflineDAoC.ActiveEmoteMenu";
        private const int MenuLifetimeMilliseconds = 600_000;
        private const ushort InvisibleModel = 150;
        private const string NextPage = "next page";
        private const string PreviousPage = "previous page";

        private readonly GamePlayer _owner;
        private readonly GameObject _previousTarget;
        private readonly List<string[]> _pages = EmoteMenuCatalog.Paginate(EmoteMenuCatalog.Names);
        private int _page;
        private ECSGameTimer _expirationTimer;
        private bool _closed;

        private EmoteListMenu(GamePlayer owner)
        {
            _owner = owner;
            _previousTarget = owner.TargetObject;
            Name = "Emote Menu";
            Realm = owner.Realm;
            Level = 1;
            Model = InvisibleModel;
            Size = 1;
            Flags = eFlags.PEACE | eFlags.DONTSHOWNAME;
            X = owner.X;
            Y = owner.Y;
            Z = owner.Z;
            Heading = owner.Heading;
            CurrentRegionID = owner.CurrentRegionID;
        }

        internal static bool Open(GamePlayer player)
        {
            if (player?.CurrentRegion == null)
                return false;

            player.TempProperties.GetProperty<EmoteListMenu>(ActiveMenuProperty)?.Close(true);

            var menu = new EmoteListMenu(player);
            if (!menu.AddToWorld())
                return false;

            player.TempProperties.SetProperty(ActiveMenuProperty, menu);
            player.TargetObject = menu;
            player.Out.SendChangeTarget(menu);
            menu._expirationTimer = new ECSGameTimer(menu, _ =>
            {
                menu.Close(true);
                return 0;
            }, MenuLifetimeMilliseconds);
            menu.SendPage();
            return true;
        }

        private void SendPage() =>
            _owner.Out.SendMessage(EmoteMenuCatalog.PageText(_pages, _page), eChatType.CT_Say, eChatLoc.CL_PopupWindow);

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!ReferenceEquals(source, _owner) || string.IsNullOrWhiteSpace(text))
                return false;

            string clicked = text.Trim().Trim('[', ']').Trim().ToLowerInvariant();
            if (clicked == NextPage || clicked == PreviousPage)
            {
                _page = Math.Clamp(_page + (clicked == NextPage ? 1 : -1), 0, _pages.Count - 1);
                SendPage();
            }
            else if (EmoteMenuCatalog.TryReadEmote(text, EmoteMenuCatalog.Names, out string name, out bool macro))
            {
                if (macro)
                    // /macro belongs to the client: the server cannot run it, only tell the line to type.
                    _owner.Out.SendMessage($"Type this in the chat to make the macro: /macro {name} /{name}",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                else
                    DoEmote(name);
            }
            else
                return false;

            // Keep the invisible conversation target so several clicks work without typing /emotelist again.
            if (!_closed && _owner.ObjectState is eObjectState.Active && _owner.CurrentRegion == CurrentRegion)
            {
                _owner.TargetObject = this;
                _owner.Out.SendChangeTarget(this);
            }
            return true;
        }

        /// <summary>The emote runs as the typed command would, aimed at what the player had targeted before the menu opened.</summary>
        private void DoEmote(string name)
        {
            _owner.TargetObject = _previousTarget?.ObjectState is eObjectState.Active && _previousTarget.CurrentRegion == _owner.CurrentRegion
                ? _previousTarget
                : null;
            ScriptMgr.HandleCommand(_owner.Client, "/" + name);
        }

        private void Close(bool restoreTarget)
        {
            if (_closed)
                return;

            _closed = true;
            _expirationTimer?.Stop();
            _expirationTimer = null;

            if (ReferenceEquals(_owner?.TempProperties.GetProperty<EmoteListMenu>(ActiveMenuProperty), this))
                _owner.TempProperties.RemoveProperty(ActiveMenuProperty);

            if (restoreTarget && _owner?.ObjectState is eObjectState.Active && ReferenceEquals(_owner.TargetObject, this))
            {
                GameObject target = _previousTarget?.ObjectState is eObjectState.Active &&
                                    _previousTarget.CurrentRegion == _owner.CurrentRegion
                    ? _previousTarget
                    : null;
                _owner.TargetObject = target;
                _owner.Out.SendChangeTarget(target);
            }

            Delete();
        }
    }

    [CmdAttribute("&emotelist", ePrivLevel.Player, "Opens a window with every emote: click one to do it",
        "/emotelist")]
    public sealed class EmoteListCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (!EmoteListMenu.Open(client.Player))
                DisplayMessage(client, "The emote window could not open here.");
        }
    }
}
