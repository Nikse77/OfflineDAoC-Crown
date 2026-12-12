using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace OfflineDaoc.Dashboard.Desktop.Web;

// The actions of the web service (phase 2, owner 2026-11-18): the dashboard's buttons, with the one key.
internal sealed partial class WebService
{
    private bool ActionsOn()
    {
        WebSettings settings = _settings();
        return WebAdmin.ActionsAllowed(true, settings.ActionsEnabled, settings.AdminKey);
    }

    private static JobDto ToDto(Job job) =>
        new(job.Id, job.Kind, job.State, job.CreatedUtc, job.FinishedUtc, job.Done, job.Total, job.Message);

    private static IResult Reply(ActionOutcome outcome) => outcome.Kind switch
    {
        OutcomeKind.Done => Json(new { code = outcome.Code, message = outcome.Message }),
        OutcomeKind.Invalid => Problem(StatusCodes.Status400BadRequest, outcome.Code, outcome.Message),
        OutcomeKind.NotFound => Problem(StatusCodes.Status404NotFound, outcome.Code, outcome.Message),
        _ => Problem(StatusCodes.Status409Conflict, outcome.Code, outcome.Message),
    };

    private static IResult Reply((ActionOutcome? Refusal, Job? Job) started) =>
        started.Refusal != null ? Reply(started.Refusal) : Json(ToDto(started.Job!), StatusCodes.Status202Accepted);

    private static IResult ConfirmRequired(string text) =>
        Problem(StatusCodes.Status400BadRequest, "confirm-required", $"Send \"confirm\": \"{text}\" to confirm.");

    /// <summary>The body of a request, or null when there is none or it is not valid JSON of that shape.</summary>
    private static Task<T?> Body<T>(HttpRequest request) where T : class => WebBody.ReadAsync<T>(request);

    private static string Address(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "?";

    /// <summary>Off unless the actions switch is on, and only with the one key; wrong keys are counted and then blocked.</summary>
    private void MapActions(RouteGroupBuilder api)
    {
        RouteGroupBuilder admin = api.MapGroup(string.Empty);
        admin.AddEndpointFilter(async (context, next) =>
        {
            HttpContext http = context.HttpContext;
            if (!ActionsOn())
                return Problem(StatusCodes.Status403Forbidden, "actions-off", "The actions are turned off in the dashboard's options.");
            string address = Address(http);
            long now = Environment.TickCount64;
            if (_throttle.IsBlocked(address, now))
                return Problem(StatusCodes.Status429TooManyRequests, "too-many-attempts", "Too many wrong keys; try again in a few minutes.");
            string? supplied = http.Request.Headers["X-Admin-Key"].FirstOrDefault();
            if (!WebAdmin.KeyMatches(supplied, _settings().AdminKey))
            {
                _throttle.Failed(address, now);
                _actions.Log(address, http.Request.Method + " " + http.Request.Path, "wrong or missing key");
                return Problem(StatusCodes.Status401Unauthorized, "unauthorized", "The key is missing or wrong.");
            }

            _throttle.Succeeded(address);
            return await next(context);
        });

        admin.MapPost("/server/start", async (HttpContext http) =>
        {
            var body = await Body<StartServerRequest>(http.Request);
            return Reply(await _actions.StartServerAsync(Address(http), body?.IgnoreLowMemory == true));
        });

        admin.MapPost("/server/stop", async (HttpContext http) =>
        {
            var body = await Body<StopServerRequest>(http.Request);
            if (!WebAdmin.ConfirmOk(body?.Confirm, WebAdmin.ConfirmStopServer)) return ConfirmRequired(WebAdmin.ConfirmStopServer);
            bool force = body?.ForceIfNotStartedHere == true;
            if (force && !WebAdmin.ConfirmOk(body?.ConfirmForce, WebAdmin.ConfirmForceClose))
                return ConfirmRequired(WebAdmin.ConfirmForceClose);
            return Reply(await _actions.StopServerAsync(Address(http), force));
        });

        admin.MapPost("/bots", async (HttpContext http) =>
        {
            var body = await Body<CreateBotsRequest>(http.Request);
            if (body == null) return Problem(StatusCodes.Status400BadRequest, "invalid", "Send realm, count and level.");
            return body.ClassId is int classId
                ? Reply(await _actions.CreateBotsSpecificAsync(Address(http), body.Realm ?? string.Empty, classId, body.Count, body.Level))
                : Reply(await _actions.CreateBotsAsync(Address(http), body.Realm ?? string.Empty, body.Count, body.Level));
        });

        admin.MapDelete("/bots/{id:long}", async (long id, HttpContext http) => Reply(await _actions.DeleteBotAsync(Address(http), id)));

        admin.MapPost("/bots/delete-all", async (HttpContext http) =>
        {
            var body = await Body<ConfirmRequest>(http.Request);
            if (!WebAdmin.ConfirmOk(body?.Confirm, WebAdmin.ConfirmDeleteAllBots)) return ConfirmRequired(WebAdmin.ConfirmDeleteAllBots);
            return Reply(await _actions.DeleteAllBotsAsync(Address(http)));
        });

        admin.MapPost("/bots/delete-matching", async (HttpContext http) =>
        {
            var body = await Body<DeleteMatchingBotsRequest>(http.Request);
            if (body == null) return Problem(StatusCodes.Status400BadRequest, "invalid", "Send level, classId and confirm.");
            if (!WebAdmin.ConfirmOk(body.Confirm, WebAdmin.ConfirmDeleteMatchingBots)) return ConfirmRequired(WebAdmin.ConfirmDeleteMatchingBots);
            return Reply(await _actions.DeleteMatchingBotsAsync(Address(http), body.Level, body.ClassId));
        });

        admin.MapPost("/bots/{id:long}/teleport", async (long id, HttpContext http) => Reply(await _actions.TeleportAsync(Address(http), id)));

        foreach (string action in WebAdmin.EventActions)
        {
            string name = action;
            admin.MapPost($"/events/{{id}}/{name}", async (string id, HttpContext http) =>
            {
                var body = await Body<EventRequest>(http.Request);
                int realm = body?.ActingRealm ?? 1;
                if (realm is < 1 or > 3) return Problem(StatusCodes.Status400BadRequest, "invalid", "actingRealm must be 1, 2 or 3.");
                (RvrObjective? target, ActionOutcome? refusal) = _actions.CheckEvent(name, id);
                if (refusal != null) return Reply(refusal);
                string needed = WebAdmin.EventConfirmation(name, target!.Kind);
                if (needed.Length > 0 && !WebAdmin.ConfirmOk(body?.Confirm, needed)) return ConfirmRequired(needed);
                return Reply(await _actions.EventAsync(Address(http), name, id, realm));
            });
        }

        admin.MapPut("/options", async (HttpContext http) =>
        {
            var body = await Body<OptionsDto>(http.Request);
            if (body == null) return Problem(StatusCodes.Status400BadRequest, "invalid", "Send the options.");
            ActionOutcome outcome = await _actions.SaveOptionsAsync(Address(http), body);
            return outcome.Kind == OutcomeKind.Done ? Json(body) : Reply(outcome);
        });

        admin.MapPut("/goals", async (HttpContext http) =>
        {
            var body = await Body<GoalsDto>(http.Request);
            if (body?.Levels1To14 == null || body.Levels15To19 == null || body.Levels20To24 == null ||
                body.Levels25To29 == null || body.Levels30To35 == null || body.Levels36To49 == null || body.Level50 == null)
                return Problem(StatusCodes.Status400BadRequest, "invalid", "Send the seven rows of goals.");
            ActionOutcome outcome = await _actions.SaveGoalsAsync(Address(http), body);
            return outcome.Kind == OutcomeKind.Done ? Json(body) : Reply(outcome);
        });

        admin.MapPut("/population-settings", async (HttpContext http) =>
        {
            var body = await Body<PopulationSettingsDto>(http.Request);
            if (body == null) return Problem(StatusCodes.Status400BadRequest, "invalid", "Send the auto population settings.");
            ActionOutcome outcome = await _actions.SavePopulationSettingsAsync(Address(http), body);
            return outcome.Kind == OutcomeKind.Done ? Json(body) : Reply(outcome);
        });

        admin.MapPost("/keeps/reset", async (HttpContext http) =>
        {
            var body = await Body<ConfirmRequest>(http.Request);
            if (!WebAdmin.ConfirmOk(body?.Confirm, WebAdmin.ConfirmResetKeeps)) return ConfirmRequired(WebAdmin.ConfirmResetKeeps);
            return Reply(await _actions.ResetKeepsAsync(Address(http)));
        });

        admin.MapPost("/records/delete-all", async (HttpContext http) =>
        {
            var body = await Body<ConfirmRequest>(http.Request);
            if (!WebAdmin.ConfirmOk(body?.Confirm, WebAdmin.ConfirmDeleteRecords)) return ConfirmRequired(WebAdmin.ConfirmDeleteRecords);
            return Reply(await _actions.DeleteRecordsAsync(Address(http)));
        });

        admin.MapGet("/jobs/{id}", (string id) =>
        {
            Job? job = _actions.Jobs.Find(id);
            return job == null ? NotFound("No such job.") : Json(ToDto(job));
        });
    }
}
