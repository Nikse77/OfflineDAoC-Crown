#nullable enable

using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>
/// Reads a JSON request body. <c>HttpClient.PostAsJsonAsync</c> may send it chunked, with no <c>Content-Length</c>, so a missing
/// length is not "no body": read it and let the JSON decide. An empty or invalid body is null, as the callers expect.
/// </summary>
internal static class WebBody
{
    public static async Task<T?> ReadAsync<T>(HttpRequest request) where T : class
    {
        if (request.ContentLength == 0)
            return null;
        try { return await request.ReadFromJsonAsync<T>(); }
        catch (JsonException) { return null; }
    }
}
