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
}
