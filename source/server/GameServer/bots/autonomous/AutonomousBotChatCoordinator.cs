using System;
using System.Linq;
using DOL.GS.PacketHandler;

namespace DOL.GS;

/// <summary>
/// Delivery engine for bot chat. It formats and sends the lines; the content and the moment of
/// each message belong to the feature that owns the event.
/// </summary>
public static class AutonomousBotChatCoordinator
{
    /// <summary>The player's faction message is delivered to the realm; this does not start bot replies.</summary>
    public static void OnPlayerFactionChat(GamePlayer player, string message)
    {
        if (player == null || string.IsNullOrWhiteSpace(message))
            return;
        BroadcastFaction(player.Name, player.Realm, message);
    }

    /// <summary>A bot that may speak: alive, active, autonomous, not a temporary helper and not riding.</summary>
    public static bool Eligible(GameBot bot) => bot?.IsAutonomousWorldBot == true && !bot.IsTemporaryGroupHelper &&
        bot.IsAlive && bot.ObjectState == GameObject.eObjectState.Active && !bot.InCombat && !bot.IsCasting &&
        !bot.IsOnStableMasterRoute && !bot.IsOnHorse;

    /// <summary>Schedules an action after a delay, provided the speaker is still eligible.</summary>
    public static void Schedule(GameBot speaker, int delay, Action action)
    {
        if (speaker == null || action == null)
            return;
        _ = new ECSGameTimer(speaker, timer =>
        {
            if (Eligible(speaker) && !speaker.InCombat && !speaker.IsCasting)
                action();
            return 0;
        }, delay);
    }

    /// <summary>True when at least one player of the realm is online.</summary>
    public static bool HasFactionAudience(eRealm realm) => ClientService.Instance.GetPlayersOfRealm(realm).Count > 0;

    /// <summary>True when a player is within local chat range of the bot.</summary>
    public static bool HasLocalAudience(GameBot bot) => bot?.CurrentRegion != null &&
        ClientService.Instance.GetPlayersOfRegion(bot.CurrentRegion)
            .Any(player => player.ObjectState == GameObject.eObjectState.Active &&
                           bot.IsWithinRadius(player, WorldMgr.SAY_DISTANCE));

    /// <summary>True when the text contains the whole name, case-insensitively.</summary>
    public static bool ContainsMention(string message, string name)
    {
        if (string.IsNullOrWhiteSpace(message) || string.IsNullOrWhiteSpace(name))
            return false;
        int start = 0;
        while ((start = message.IndexOf(name, start, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            int end = start + name.Length;
            bool left = start == 0 || !char.IsLetterOrDigit(message[start - 1]);
            bool right = end == message.Length || !char.IsLetterOrDigit(message[end]);
            if (left && right)
                return true;
            start = end;
        }
        return false;
    }

    /// <summary>
    /// The faction chat line: "(Speaker) &lt;Faction&gt; text", at most 240 characters of text, null for an empty text. With
    /// <paramref name="localTime"/> it starts with that clock time as HH:mm (owner 2026-11-19: the announcements of the event
    /// notices and of the group leaders carry the local time of the server PC, not the game's time).
    /// </summary>
    public static string FactionLine(string speakerName, string message, DateTime? localTime = null)
    {
        string safe = (message ?? string.Empty).Trim();
        if (safe.Length == 0)
            return null;
        if (safe.Length > 240)
            safe = safe[..240];
        string stamp = localTime.HasValue ? localTime.Value.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) + " " : string.Empty;
        return $"{stamp}({speakerName}) <Faction> {safe}";
    }

    /// <param name="timestamp">Puts the local time of the server PC in front of the line (event notices and leaders' announcements).</param>
    public static void BroadcastFaction(string speakerName, eRealm realm, string message, bool timestamp = false)
    {
        string formatted = FactionLine(speakerName, message, timestamp ? DateTime.Now : null);
        if (formatted == null)
            return;
        foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRealm(realm))
            player.Out.SendMessage(formatted, eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow);
    }
}
