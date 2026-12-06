using System.Data.SQLite;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using DOL.GS;
using OfflineDaoc.Configuration;
using OfflineDaoc.Launcher;

namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>
/// The web service of the dashboard (owner 2026-11-18, contract in <c>openapi.yaml</c>): the data the tabs show, read-only, and the
/// files of the web dashboard. It runs inside the dashboard only (the client-only program has none), listens on this computer and its private
/// network addresses only, and answers from the last picture; <c>POST /refresh</c> is the REFRESH button.
/// </summary>
internal sealed partial class WebService : IAsyncDisposable
{
    public const string ContractVersion = "1.0.0";

    private readonly Install _install;
    private readonly WebPicture _picture;
    private readonly WebActions _actions;
    private readonly Func<WebSettings> _settings;
    private readonly FailureThrottle _throttle = new();
    private WebApplication? _app;

    public WebService(Install install, ServerControl server, RosterAdmin roster, ServerSettings serverSettings, IWebWindow window,
        Func<WebSettings> settings)
    {
        _install = install;
        _settings = settings;
        _picture = new WebPicture(new SnapshotReader(install, server));
        _actions = new WebActions(install, server, roster, serverSettings, window, _picture);
    }

    /// <summary>The address a browser on the local network opens, while the service listens.</summary>
    public string? BrowserAddress { get; private set; }

    public bool IsRunning => _app != null;

    /// <summary>Starts listening. The message says where, or why it could not.</summary>
    public async Task<(bool Started, string Message)> StartAsync()
    {
        if (_app != null)
            return (true, BrowserAddress ?? string.Empty);

        IReadOnlyList<IPAddress> addresses = WebPolicy.ListenAddresses(LocalAddresses());
        try
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.AddServerHeader = false;
                options.Limits.MaxRequestBodySize = 64 * 1024;
                options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
                options.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(30);
                foreach (IPAddress address in addresses)
                    options.Listen(address, WebPolicy.Port);
            });
            WebApplication app = builder.Build();
            MapEverything(app);
            await app.StartAsync();
            _app = app;
            BrowserAddress = WebPolicy.BrowserAddress(addresses);
            WarmClientManifest();
            WarmGameClientManifest();
            return (true, BrowserAddress);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Net.Sockets.SocketException)
        {
            return (false, "The web service could not start: " + ex.Message);
        }
    }

    /// <summary>
    /// Hashes the client program's files in the background, so that the first client to ask for the manifest does not wait for 140 MB to be
    /// read (the client gives the server a few seconds before it plays with what it has).
    /// </summary>
    private void WarmClientManifest()
    {
        string folder = ClientPackageFolder();
        _ = Task.Run(() =>
        {
            try { if (Directory.Exists(folder)) ClientManifest.Build(folder); }
            catch (IOException) { /* it is built again when a client asks */ }
            catch (UnauthorizedAccessException) { }
        });
    }

    /// <summary>
    /// Owner 2026-11-26: hashes the game client files named in client-sync-files.txt in the background, so the first client check does not
    /// wait for them. A missing or invalid list is not an error here; the manifest route reports it when a client asks.
    /// </summary>
    private void WarmGameClientManifest()
    {
        string root = Path.Combine(_install.Runtime, GameClientManifest.RootFolderName);
        string list = Path.Combine(root, GameClientManifest.ListFileName);
        _ = Task.Run(() =>
        {
            try { if (File.Exists(list)) GameClientManifest.Build(root, list); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidDataException) { }
        });
    }

    public async Task StopAsync()
    {
        WebApplication? app = _app;
        _app = null;
        BrowserAddress = null;
        if (app == null)
            return;
        try
        {
            await app.StopAsync();
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private static IEnumerable<IPAddress> LocalAddresses()
    {
        foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up)
                continue;
            foreach (UnicastIPAddressInformation address in adapter.GetIPProperties().UnicastAddresses)
                yield return address.Address;
        }
    }

    private string ClientPackageFolder() => Path.Combine(_install.Runtime, "dashboard-client");

    /// <summary>The version of the client-only program the server offers, read from its main library.</summary>
    private (string Version, string Commit, string BuildTime) ClientBuildInfo()
    {
        string dll = Path.Combine(ClientPackageFolder(), ClientManifest.ProgramLibrary);
        try
        {
            string product = FileVersionInfo.GetVersionInfo(dll).ProductVersion ?? string.Empty;
            string version = product;
            string commit = "?";
            int plus = product.IndexOf('+');
            if (plus >= 0)
            {
                version = product[..plus];
                commit = product[(plus + 1)..];
                if (commit.Length > 8)
                    commit = commit[..8];
            }

            string build = File.Exists(dll)
                ? File.GetLastWriteTimeUtc(dll).ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
                : "?";
            return (string.IsNullOrWhiteSpace(version) ? "?" : version,
                string.IsNullOrWhiteSpace(commit) ? "?" : commit, build);
        }
        catch (Exception)
        {
            return ("?", "?", "?");
        }
    }

    private static readonly (int Id, string Name)[] ClassRealms = [(1, "Albion"), (2, "Midgard"), (3, "Hibernia")];

    private static IResult Json(object value, int status = StatusCodes.Status200OK) => Results.Json(value, statusCode: status);

    private static IResult Problem(int status, string code, string message) => Json(new ProblemDto(code, message), status);

    private static readonly IResult NoPicture = Problem(StatusCodes.Status409Conflict, "no-picture",
        "There is no picture yet: call POST /api/v1/refresh first.");

    private static IResult NotFound(string what) => Problem(StatusCodes.Status404NotFound, "not-found", what);

    private void MapEverything(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            context.Response.Headers["Cache-Control"] = "no-store";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            bool api = context.Request.Path.StartsWithSegments("/api");
            if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) &&
                !HttpMethods.IsPost(context.Request.Method) &&
                !(api && (HttpMethods.IsPut(context.Request.Method) || HttpMethods.IsDelete(context.Request.Method))))
            {
                context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                return;
            }
            await next();
        });

        MapWebApp(app);

        RouteGroupBuilder api = app.MapGroup("/api/v1");

        api.MapGet("/capabilities", () =>
        {
            ServerBuild server = ServerBuildInfo.Read(_install.ServerDirectory);
            (string clientVersion, string clientCommit, string clientBuildTime) = ClientBuildInfo();
            return Json(new CapabilitiesDto(ContractVersion, AppVersion.Current, AppVersion.Commit, AppVersion.BuildTime,
                server.Version, server.Commit, server.BuildTime, clientVersion, clientCommit, clientBuildTime,
                true, ActionsOn(), _picture.Current != null,
                WebPaging.MaximumPageSize, Directory.Exists(ClientPackageFolder())));
        });

        // The client-only program as a zip (owner 2026-11-18): read only, nothing secret in it, and as private as the rest of the service.
        api.MapGet("/client-package.zip", async (HttpContext http) =>
        {
            string folder = ClientPackageFolder();
            if (!Directory.Exists(folder))
                return Problem(StatusCodes.Status404NotFound, "no-client-package", "The client-only program is not installed (the 'dashboard-client' folder of the runtime).");
            string host = http.Request.Host.Host;
            string? address = ServerAddress.IsValid(host) ? ClientPackage.AddressForClient(host) : null;
            http.Response.ContentType = "application/zip";
            http.Response.Headers.ContentDisposition = "attachment; filename=\"OfflineDaoc-client.zip\"";
            // The zip library writes synchronously; this one response may.
            http.Features.Get<IHttpBodyControlFeature>()!.AllowSynchronousIO = true;
            await Task.Run(() => ClientPackage.Write(http.Response.Body, folder, address));
            return Results.Empty;
        });

        // The self-update of the client-only program (owner 2026-11-24): the list of its files with their hashes, and one file at a time.
        // Read only, like the zip. A file is served only from inside the client folder.
        api.MapGet("/client-manifest", async () =>
        {
            string folder = ClientPackageFolder();
            if (!Directory.Exists(folder))
                return Problem(StatusCodes.Status404NotFound, "no-client-package", "The client-only program is not installed (the 'dashboard-client' folder of the runtime).");
            return Json(await Task.Run(() => ClientManifest.Build(folder)));
        });

        api.MapGet("/client-file", (string? path) =>
        {
            string folder = ClientPackageFolder();
            if (!Directory.Exists(folder))
                return Problem(StatusCodes.Status404NotFound, "no-client-package", "The client-only program is not installed (the 'dashboard-client' folder of the runtime).");
            if (!ClientUpdate.IsSafeRelativePath(path))
                return Problem(StatusCodes.Status400BadRequest, "bad-path", "The path must be relative, with '/', and stay inside the client folder.");
            string root = Path.GetFullPath(folder);
            string full = Path.GetFullPath(Path.Combine(root, path!.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
                return NotFound("The client program has no such file.");
            return Results.Stream(new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), "application/octet-stream");
        });

        // The game client files the server keeps in sync (owner 2026-11-26). The list is runtime\client-opendaoc\client-sync-files.txt;
        // every path in it is relative to client-opendaoc. Read only, and a file is served only when the current list names it.
        api.MapGet("/game-client-manifest", async () =>
        {
            string root = Path.Combine(_install.Runtime, GameClientManifest.RootFolderName);
            string list = Path.Combine(root, GameClientManifest.ListFileName);
            if (!File.Exists(list))
                return Problem(StatusCodes.Status404NotFound, "no-game-client-update",
                    "The game client update list is not installed (runtime\\client-opendaoc\\client-sync-files.txt).");
            try
            {
                return Json(await Task.Run(() => GameClientManifest.Build(root, list)));
            }
            catch (InvalidDataException ex)
            {
                return Problem(StatusCodes.Status409Conflict, "game-client-list", ex.Message);
            }
            catch (IOException ex)
            {
                return Problem(StatusCodes.Status409Conflict, "game-client-files", ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                return Problem(StatusCodes.Status409Conflict, "game-client-files", ex.Message);
            }
        });

        api.MapGet("/game-client-file", (string? path) =>
        {
            string root = Path.Combine(_install.Runtime, GameClientManifest.RootFolderName);
            string list = Path.Combine(root, GameClientManifest.ListFileName);
            if (!File.Exists(list))
                return Problem(StatusCodes.Status404NotFound, "no-game-client-update",
                    "The game client update list is not installed (runtime\\client-opendaoc\\client-sync-files.txt).");
            if (!ClientUpdate.IsSafeRelativePath(path))
                return Problem(StatusCodes.Status400BadRequest, "bad-path", "The path must be relative, with '/', and stay inside client-opendaoc.");
            if (!GameClientManifest.IsListed(root, list, path))
                return NotFound("The game client update list does not contain that file.");
            string fullRoot = Path.GetFullPath(root);
            string full = Path.GetFullPath(Path.Combine(fullRoot, path!.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
                return NotFound("The game client has no such file.");
            return Results.Stream(new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), "application/octet-stream");
        });

        api.MapGet("/status", () => Json(WebMapper.Status(_picture.Current, _picture.Refreshing)));

        api.MapPost("/refresh", async () =>
        {
            try
            {
                Picture picture = await _picture.RefreshAsync();
                return Json(WebMapper.Status(picture, false));
            }
            catch (Exception ex) when (ex is SQLiteException or IOException or UnauthorizedAccessException or JsonException)
            {
                return Problem(StatusCodes.Status503ServiceUnavailable, "refresh-failed", "The dashboard could not read the world.");
            }
        });

        api.MapGet("/population", (string? realm, string? band, string? q, bool? onlineOnly, bool? parkedOnly, int? page, int? pageSize, string? sort, bool? desc) =>
        {
            Picture? picture = _picture.Current;
            if (picture == null) return NoPicture;
            List<BotRow> rows = picture.Snapshot.Bots
                .Where(bot => string.IsNullOrEmpty(realm) || bot.Realm.Equals(realm, StringComparison.OrdinalIgnoreCase))
                .Where(bot => string.IsNullOrEmpty(band) || PopulationBreakdown.BandOf(bot.Level) == band)
                .Where(bot => onlineOnly != true || bot.IsOnline)
                .Where(bot => parkedOnly != true || bot.IsParked)
                .Where(bot => WebPaging.Matches(q, bot.Name, bot.ClassName, bot.ZoneName, bot.Activity)).ToList();
            var slice = WebPaging.Slice(WebPaging.Order(rows.Select(WebMapper.Bot), sort, desc == true, WebSorting.Bots, bot => bot.Name), page, pageSize);
            return Json(new BotPageDto(picture.UpdatedUtc, slice.Total, slice.Page, slice.PageSize, slice.Items,
                WebMapper.PopulationSummary(picture.Snapshot.Bots.Where(bot =>
                    string.IsNullOrEmpty(realm) || bot.Realm.Equals(realm, StringComparison.OrdinalIgnoreCase)))));
        });

        api.MapGet("/bots/{id:long}", (long id) =>
        {
            Picture? picture = _picture.Current;
            if (picture == null) return NoPicture;
            BotRow? bot = picture.Snapshot.Bots.FirstOrDefault(row => row.BotId == id);
            return bot == null ? NotFound("No bot has this id.") : Json(WebMapper.Bot(bot));
        });

        api.MapGet("/groups", (string? kind, string? q) =>
        {
            Picture? picture = _picture.Current;
            if (picture == null) return NoPicture;
            List<GroupDto> groups = picture.Snapshot.Groups
                .Select(WebMapper.Group)
                .Where(group => string.IsNullOrEmpty(kind) || group.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase))
                .Where(group => WebPaging.Matches(q, group.SharedGoal, group.LeaderName, group.Status,
                    string.Join(' ', group.Members.Select(member => member.Name + " " + member.ZoneName))))
                .OrderBy(group => group.Id, StringComparer.OrdinalIgnoreCase).ToList();
            return Json(new GroupsDto(picture.UpdatedUtc, groups));
        });

        // The Active RVR tab: the bots that are online on an RvR task.
        api.MapGet("/rvr", (string? realm, string? q, int? page, int? pageSize, string? sort, bool? desc) =>
        {
            Picture? picture = _picture.Current;
            if (picture == null) return NoPicture;
            List<BotRow> rows = picture.Snapshot.Bots
                .Where(bot => bot.IsOnline && !bot.DeletionQueued && bot.ObjectiveKind.Equals("RvR", StringComparison.OrdinalIgnoreCase))
                .Where(bot => string.IsNullOrEmpty(realm) || bot.Realm.Equals(realm, StringComparison.OrdinalIgnoreCase))
                .Where(bot => WebPaging.Matches(q, bot.Name, bot.ClassName, bot.ZoneName, bot.Activity)).ToList();
            var slice = WebPaging.Slice(WebPaging.Order(rows.Select(WebMapper.Bot), sort, desc == true, WebSorting.Bots, bot => bot.Name), page, pageSize);
            return Json(new BotPageDto(picture.UpdatedUtc, slice.Total, slice.Page, slice.PageSize, slice.Items));
        });

        api.MapGet("/battlegrounds", () =>
        {
            Picture? picture = _picture.Current;
            if (picture == null) return NoPicture;
            return Json((picture.Snapshot.RvrWorld?.Battlegrounds ?? []).Select(WebMapper.Battleground).ToList());
        });

        api.MapGet("/frontiers", () =>
        {
            Picture? picture = _picture.Current;
            if (picture == null) return NoPicture;
            return Json((picture.Snapshot.Keeps ?? [])
                .OrderBy(keep => keep.Location, StringComparer.OrdinalIgnoreCase).ThenBy(keep => keep.Name, StringComparer.OrdinalIgnoreCase)
                .Select(WebMapper.Keep).ToList());
        });

        api.MapGet("/leaders", () =>
        {
            Picture? picture = _picture.Current;
            if (picture == null) return NoPicture;
            return Json((picture.Snapshot.Leaders ?? []).Select(WebMapper.Leader).ToList());
        });

        api.MapGet("/rulers", () =>
        {
            Picture? picture = _picture.Current;
            if (picture == null) return NoPicture;
            return Json(WebMapper.Rulers(picture.Snapshot.Rulers));
        });

        api.MapGet("/wanted", () =>
        {
            Picture? picture = _picture.Current;
            if (picture == null) return NoPicture;
            return Json((picture.Snapshot.Wanted ?? []).Select(WebMapper.Wanted).ToList());
        });

        api.MapGet("/wanted/records", () =>
        {
            Picture? picture = _picture.Current;
            if (picture == null) return NoPicture;
            return Json((picture.Snapshot.StreakRecords ?? []).Select(WebMapper.StreakRecord).ToList());
        });

        api.MapGet("/classes", () => Json(ClassRealms.Select(realm => new RealmClassesDto(realm.Name,
            OfflineDaoc.Launcher.BotCharacterGenerator.ClassesOf(realm.Id).Select(entry => new ClassRefDto(entry.Id, entry.Name)).ToList())).ToList()));

        api.MapGet("/classes/{id:int}", async (int id) =>
        {
            (string Realm, string Name)? found = null;
            foreach ((int Id, string Name) realm in ClassRealms)
                foreach ((int Id, string Name) entry in OfflineDaoc.Launcher.BotCharacterGenerator.ClassesOf(realm.Id))
                    if (entry.Id == id) found = (realm.Name, entry.Name);
            if (found == null)
                return NotFound("No class of this server has this id.");
            try
            {
                var specs = await Task.Run(() => ClassSkillsStore.Read(_install.Database, id));
                var builds = await Task.Run(() => ClassSkillsStore.ReadBuilds(_install.Database, id));
                return Json(new ClassSkillsDto(id, found.Value.Name, found.Value.Realm,
                    builds.Select(build => new ClassBuildDto(build.Build, build.Bots)).ToList(),
                    specs.Select(spec => new SkillSpecDto(spec.Name,
                    spec.Lines.Select(line => new SkillLineDto(line.Name, line.IsBase, line.IsStyles, line.Effects.Select(effect => new SkillEffectDto(effect.Effect,
                        effect.Levels.Select(level => new SkillLevelDto(level.Level, level.Description)).ToList())).ToList())).ToList())).ToList()));
            }
            catch (Exception ex) when (ex is SQLiteException or IOException or UnauthorizedAccessException)
            {
                return Problem(StatusCodes.Status503ServiceUnavailable, "database-unavailable", "The world database could not be read.");
            }
        });

        api.MapGet("/events", (bool? activeOnly) =>
        {
            Picture? picture = _picture.Current;
            if (picture == null) return NoPicture;
            return Json((picture.Snapshot.RvrWorld?.Objectives ?? [])
                .Where(item => !item.IsProtectedPortal && (activeOnly != true || item.IsActiveEvent))
                .Select(WebMapper.Objective).ToList());
        });

        api.MapGet("/events/{id}/bots", (string id) =>
        {
            Picture? picture = _picture.Current;
            if (picture == null) return NoPicture;
            RvrWorldSnapshot? world = picture.Snapshot.RvrWorld;
            if (world == null || !world.Objectives.Any(item => item.Id == id))
                return NotFound("No event has this id.");
            return Json((world.Participants ?? []).Where(item => item.EventId == id).Select(WebMapper.Participant).ToList());
        });

        api.MapGet("/records", async (string? kind, string? realm, string? outcome, string? q, int? page, int? pageSize, string? sort, bool? desc) =>
        {
            int size = Math.Clamp(pageSize ?? 100, 1, 500);
            int number = Math.Max(1, page ?? 1);
            try
            {
                var result = await Task.Run(() => RealmEventRecordStore.Read(_install.EventRecords, realm ?? string.Empty,
                    kind ?? string.Empty, outcome ?? string.Empty, q ?? string.Empty, number - 1, size, sort ?? string.Empty, desc == true));
                return Json(new RecordPageDto((int)result.Total, number, size, result.Rows.Select(WebMapper.Record).ToList()));
            }
            catch (Exception ex) when (ex is SQLiteException or IOException or UnauthorizedAccessException)
            {
                return Problem(StatusCodes.Status503ServiceUnavailable, "records-unavailable", "The event records could not be read.");
            }
        });

        api.MapGet("/exchange/listings", (string? realm, string? q, int? page, int? pageSize, string? sort, bool? desc) =>
        {
            Picture? picture = _picture.Current;
            if (picture == null) return NoPicture;
            List<AuctionRow> rows = picture.Auctions
                .Where(row => string.IsNullOrEmpty(realm) || row.State.Equals(realm, StringComparison.OrdinalIgnoreCase))
                .Where(row => WebPaging.Matches(q, row.ItemName, row.Seller)).ToList();
            var slice = WebPaging.Slice(WebPaging.Order(rows.Select(WebMapper.Listing), sort, desc == true, WebSorting.Listings, listing => listing.ItemName), page, pageSize);
            return Json(new { total = slice.Total, page = slice.Page, pageSize = slice.PageSize, listings = slice.Items });
        });

        api.MapGet("/exchange/sales", () =>
        {
            Picture? picture = _picture.Current;
            return picture == null ? NoPicture : Json(picture.Sales.Select(WebMapper.Sale).ToList());
        });

        api.MapGet("/options", () =>
        {
            Picture? picture = _picture.Current;
            return picture == null ? NoPicture : Json(WebMapper.Options(picture.Snapshot));
        });

        api.MapGet("/goals", () =>
        {
            try
            {
                return Json(WebMapper.Goals(BotGoalSettings.Load(Path.Combine(_install.ServerDirectory, BotGoalSettings.FileName))));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
            {
                return Problem(StatusCodes.Status503ServiceUnavailable, "goals-unavailable", "The goal settings could not be read.");
            }
        });

        api.MapGet("/population-settings", () =>
        {
            try
            {
                return Json(WebMapper.AutoPopulation(PopulationSettings.Load(_install.Database)));
            }
            catch (Exception ex) when (ex is SQLiteException or IOException or UnauthorizedAccessException)
            {
                return Problem(StatusCodes.Status503ServiceUnavailable, "population-settings-unavailable",
                    "The auto population settings could not be read.");
            }
        });

        MapMaps(api);
        MapActions(api);
        MapGmAccess(api);

        // Anything else under /api is an unknown call, not a page.
        api.MapFallback(() => NotFound("No such call."));
    }

    /// <summary>The files of the web dashboard, from the <c>web</c> folder next to the dashboard (changed by copying files).</summary>
    private static void MapWebApp(WebApplication app)
    {
        string root = Path.Combine(AppContext.BaseDirectory, "web");
        if (!Directory.Exists(root))
        {
            app.MapGet("/", () => Results.Text("The web dashboard files are not installed (the 'web' folder next to the dashboard).",
                "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound));
            return;
        }

        var files = new PhysicalFileProvider(root);
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
    }
}
