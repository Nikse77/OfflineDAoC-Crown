namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// Owner 2026-12-08: a relic keep under a relic raid publishes the state "Relic raid - &lt;phase&gt;" (RelicRaid.StateOfKeep), which
/// replaces the siege's own state text. The active-events filter did not know it, so the raid vanished from the list as soon as
/// its army marched (phase "Marching"). Pure.
/// </summary>
internal static class RelicRaidStatus
{
    public const string Prefix = "Relic raid";

    public static bool IsRelicRaid(string? state) =>
        state != null && state.StartsWith(Prefix, System.StringComparison.OrdinalIgnoreCase);

    /// <summary>Owner 2026-12-11 (dragon raid plan, C7): a dragon's row under a dragon raid publishes "Dragon raid - &lt;phase&gt;".</summary>
    public const string DragonPrefix = "Dragon raid";

    public static bool IsDragonRaid(string? state) =>
        state != null && state.StartsWith(DragonPrefix, System.StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Owner 2026-12-08: STOP EVENT is for a running expedition (dragon, epic dungeon, neutral raid) and for a relic keep under a
    /// running relic raid; keep sieges end on their own. Pure; the desktop and the web dashboard use the same rule.
    /// </summary>
    public static bool CanStop(string? kind, string? state, bool isActiveEvent) =>
        isActiveEvent && (kind is "Dragon" or "Epic dungeon" or "Neutral raid" || kind == "Relic keep" && IsRelicRaid(state));
}
