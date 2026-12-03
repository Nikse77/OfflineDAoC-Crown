#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.IO;
using System.Text.Json;

namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>
/// What the dashboard remembers about the web service, in <c>runtime\dashboard-web.json</c>. Off until the owner turns it on in the
/// options. Not part of the repository (the runtime folder is the player's installation).
/// </summary>
internal sealed class WebSettings
{
    public const string FileName = "dashboard-web.json";

    public bool ServiceEnabled { get; set; }

    /// <summary>The actions (phase 2) work only with this on, and only with <see cref="ServiceEnabled"/> on and a key.</summary>
    public bool ActionsEnabled { get; set; }

    /// <summary>The one key of the actions (random, made by the dashboard; shown in the options only, never in an answer or the log).</summary>
    public string AdminKey { get; set; } = string.Empty;

    /// <summary>
    /// The account the client window may turn into a GM. Empty means the server's own account. It is a limit, not a key: the client
    /// route can change only this account, and only while it is offline.
    /// </summary>
    public string GmAccount { get; set; } = string.Empty;

    /// <summary>Makes the key the first time it is needed; true when it made one.</summary>
    public bool EnsureKey()
    {
        if (AdminKey.Length >= WebAdmin.MinimumKeyLength)
            return false;
        AdminKey = WebAdmin.NewKey();
        return true;
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string PathIn(string runtime) => Path.Combine(runtime, FileName);

    /// <summary>The saved settings; a missing, empty or damaged file means "off".</summary>
    public static WebSettings Load(string runtime)
    {
        try
        {
            string path = PathIn(runtime);
            return File.Exists(path) ? JsonSerializer.Deserialize<WebSettings>(File.ReadAllText(path), Json) ?? new() : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public void Save(string runtime) => File.WriteAllText(PathIn(runtime), JsonSerializer.Serialize(this, Json));
}
