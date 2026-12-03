#nullable enable

namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>
/// The client window's GM access (owner 2026-12-03). The dashboard allows ENTER AS GM only for the account named in its options
/// (<see cref="WebSettings.GmAccount"/>; empty means the server's own account). The route is not one of the key-protected admin
/// actions: it can change only that one account, and only while the account is offline, so the client needs no key.
/// </summary>
internal static class GmAccess
{
    /// <summary>The route inside the dashboard's <c>/api/v1</c> group.</summary>
    public const string Path = "/gm-access";

    /// <summary>The full route the client calls.</summary>
    public const string FullPath = "/api/v1" + Path;

    /// <summary>The read-only picture refresh the client asks for before reading the GM status, so its online flag is current.</summary>
    public const string RefreshPath = "/api/v1/refresh";
}

/// <summary>What the client window may do with its account, and whether GM is already on.</summary>
internal sealed record GmAccessStatus(bool Allowed, bool Enabled, bool Online, string Reason);

/// <summary>The client window's request: turn GM on or off for its account.</summary>
internal sealed record GmAccessRequest(string? Account, bool Enabled);

/// <summary>The dashboard's answer when it refuses a request (the same shape as the web service's problems).</summary>
internal sealed record GmAccessProblem(string Code, string Message);
