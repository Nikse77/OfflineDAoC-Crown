#nullable enable
using System;
using System.Collections.Generic;
namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>The columns each paged list can be sorted by, named as the page names them (owner 2026-11-18).</summary>
internal static class WebSorting
{
    /// <summary>The bot columns of the Population and RvR lists. TASK LEFT is the end of the clock the bot shows; a bot that is not online goes last.</summary>
    public static readonly IReadOnlyDictionary<string, Func<BotDto, IComparable>> Bots = new Dictionary<string, Func<BotDto, IComparable>>
    {
        ["name"] = bot => bot.Name,
        ["realm"] = bot => bot.Realm,
        ["race"] = bot => bot.RaceName,
        ["gender"] = bot => bot.Gender,
        ["class"] = bot => bot.ClassName,
        ["level"] = bot => bot.Level,
        ["zone"] = bot => bot.ZoneName,
        ["task"] = TaskEnd,
        ["activity"] = bot => bot.Activity,
        ["chatStyle"] = bot => bot.ChatStyle,
        ["state"] = bot => bot.State,
        ["formation"] = bot => bot.Group == null ? "Solo roamer" : $"Warband {bot.Group.Id}",
        ["phase"] = bot => bot.Objective.Phase,
    };

    private static IComparable TaskEnd(BotDto bot)
    {
        if (bot.State != "Online") return long.MaxValue;
        string? raw = bot.Task.HasGroupClock ? bot.Task.GroupTaskExpiresUtc : bot.Task.ObjectiveExpiresUtc;
        return DateTime.TryParse(raw, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime end) ? end.Ticks : long.MaxValue;
    }
}
