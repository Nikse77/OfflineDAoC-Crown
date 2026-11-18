using System.IO;
using System.Text.Json;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// The request the dashboard writes for the server's realm events (START EVENT, RESET COOLDOWN, STOP EVENT): a
/// <c>realm-events.request.json</c> the server answers in <c>realm-events.result.json</c>. One owner for the protocol: the REALM EVENTS
/// tab and the web service both send through it.
/// </summary>
internal static class RealmEventCommands
{
    public const string RequestFile = "realm-events.request.json", ResultFile = "realm-events.result.json";

    private sealed record Result(string Id, bool Success, string Message, DateTime UpdatedUtc);

    /// <summary>
    /// Sends one request and waits up to ten seconds for the matching answer. Success is null when no answer came (the request may
    /// still be processed).
    /// </summary>
    public static async Task<(bool? Success, string Message)> SendAsync(Install install, string action, string targetId, int actingRealm,
        bool confirmed, Func<bool>? stop = null)
    {
        string id = Guid.NewGuid().ToString();
        string requestPath = Path.Combine(install.ServerDirectory, RequestFile);
        string json = JsonSerializer.Serialize(new
        {
            Id = id, Action = action, TargetId = targetId, Realm = actingRealm, CreatedUtc = DateTime.UtcNow, Confirmed = confirmed,
        });
        await File.WriteAllTextAsync(requestPath + ".tmp", json);
        File.Move(requestPath + ".tmp", requestPath, true);

        string resultPath = Path.Combine(install.ServerDirectory, ResultFile);
        for (int attempt = 0; attempt < 40; attempt++)
        {
            await Task.Delay(250);
            if (stop?.Invoke() == true)
                return (null, string.Empty);
            try
            {
                if (!File.Exists(resultPath) || new FileInfo(resultPath).Length > 8192) continue;
                Result? result = JsonSerializer.Deserialize<Result>(await File.ReadAllTextAsync(resultPath));
                if (result?.Id != id) continue;
                return (result.Success, result.Message);
            }
            catch (IOException) { }
            catch (JsonException) { }
        }

        return (null, "No acknowledgment yet. The request may still be processed; refresh before retrying.");
    }
}
