#nullable enable

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace OfflineDaoc.Dashboard.Desktop.Web;

// The client window's ENTER AS GM (owner 2026-12-03). Unlike the key-protected admin actions, this route can change only the one
// account named in the desktop Options (the server's own account when that setting is empty), and only while the account is offline.
internal sealed partial class WebService
{
    private void MapGmAccess(RouteGroupBuilder api)
    {
        api.MapGet(GmAccess.Path, (string? account) => Json(_actions.GmStatus(account, _settings())));

        api.MapPost(GmAccess.Path, async (HttpContext http) =>
        {
            GmAccessRequest? body = await Body<GmAccessRequest>(http.Request);
            if (body == null)
                return Problem(StatusCodes.Status400BadRequest, "invalid", "Send the account and the GM flag.");
            return Reply(await _actions.SetGmAsync(Address(http), body, _settings()));
        });
    }
}
