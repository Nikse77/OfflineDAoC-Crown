using System;
using System.Collections.Generic;
using System.Text;

namespace OfflineDaoc.BotChat;

/// <summary>
/// The one place that owns the bot chat personalities and their weights. This file is linked into
/// the dashboard, so the server and the launcher always use the same values and hash.
/// </summary>
public static class BotChatStyle
{
    public const string Veteran = "veteran";
    public const string Newbie = "newbie";
    public const string Joker = "joker";
    public const string Grumpy = "grumpy";

    /// <summary>Prefix of an offline_bot_commands row that changes a live bot's chat style.</summary>
    public const string CommandPrefix = "SetChatStyle:";

    public static readonly string[] All = [Veteran, Newbie, Joker, Grumpy];

    /// <summary>The weighted backfill and creation distribution, in percent.</summary>
    public static readonly IReadOnlyDictionary<string, int> Weights =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            [Veteran] = 40,
            [Newbie] = 20,
            [Joker] = 20,
            [Grumpy] = 20,
        };

    public static bool IsValid(string style) =>
        !string.IsNullOrWhiteSpace(style) &&
        (style.Trim().Equals(Veteran, StringComparison.OrdinalIgnoreCase) ||
         style.Trim().Equals(Newbie, StringComparison.OrdinalIgnoreCase) ||
         style.Trim().Equals(Joker, StringComparison.OrdinalIgnoreCase) ||
         style.Trim().Equals(Grumpy, StringComparison.OrdinalIgnoreCase));

    public static string Normalize(string style) => IsValid(style)
        ? style.Trim().ToLowerInvariant()
        : Veteran;

    /// <summary>Stable weighted assignment: the same lower-case name always gets the same style.</summary>
    public static string FromName(string name)
    {
        uint hash = Fnv1a32((name ?? string.Empty).Trim().ToLowerInvariant());
        int bucket = (int)(hash % 100);
        foreach (string style in All)
        {
            bucket -= Weights[style];
            if (bucket < 0)
                return style;
        }
        return Veteran;
    }

    /// <summary>FNV-1a 32 bit over the UTF-8 bytes of the lower-case name.</summary>
    public static uint Fnv1a32(string text)
    {
        uint hash = 2166136261;
        foreach (byte value in Encoding.UTF8.GetBytes(text ?? string.Empty))
        {
            hash ^= value;
            hash *= 16777619;
        }
        return hash;
    }
}
