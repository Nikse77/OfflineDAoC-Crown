using System.IO;
using System.Net;
using System.Text;
using DOL.GS;
using OfflineDaoc.Configuration;
using OfflineDaoc.Launcher;

namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>What the dashboard's window must do when an action of the web changes what it shows (all on the window's own thread).</summary>
internal interface IWebWindow
{
    /// <summary>Why the window is in the middle of an action of its own (creating bots, saving an option, resetting keeps), or null.</summary>
    Task<string?> BusyReasonAsync();

    Task ServerStartingAsync();

    Task ServerStoppingAsync();

    Task RefreshAsync();

    Task PopulationSettingsChangedAsync();

    double AvailableMemoryGb();

    /// <summary>After a keeps-and-relics reset the window forgets the older world snapshots too.</summary>
    Task NoteKeepRelicResetAsync(DateTime resetUtc);
}

internal enum OutcomeKind { Done, Invalid, NotFound, Refused }

/// <summary>The answer of an action: done, or why not (a code the page can show, and a sentence).</summary>
internal sealed record ActionOutcome(OutcomeKind Kind, string Code, string Message)
{
    public static ActionOutcome Done(string message = "") => new(OutcomeKind.Done, "ok", message);
    public static ActionOutcome Invalid(string message) => new(OutcomeKind.Invalid, "invalid", message);
    public static ActionOutcome NotFound(string message) => new(OutcomeKind.NotFound, "not-found", message);
    public static ActionOutcome Refused(string code, string message) => new(OutcomeKind.Refused, code, message);
}

/// <summary>
/// The actions of the web service (phase 2): the dashboard's own buttons, through the same code (RosterAdmin, ServerControl, ServerSettings,
/// KeepRelicReset, the goal and event files) and the same checks. One runs at a time; each is written to the action log, without accounts or keys.
/// </summary>
internal sealed class WebActions
{
    private readonly Install _install;
    private readonly ServerControl _server;
    private readonly RosterAdmin _roster;
    private readonly ServerSettings _settings;
    private readonly IWebWindow _window;
    private readonly WebPicture _web;
    private readonly GmAccessStore _gmAccess;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _logSync = new();

    public WebActions(Install install, ServerControl server, RosterAdmin roster, ServerSettings settings, IWebWindow window, WebPicture web)
    {
        _install = install;
        _server = server;
        _roster = roster;
        _settings = settings;
        _window = window;
        _web = web;
        _gmAccess = new GmAccessStore(install.Database);
    }

    private Picture? CurrentPicture() => _web.Current;

    public JobRegistry Jobs { get; } = new();

    private string LogPath => Path.Combine(_install.Runtime, "dashboard-web-actions.log");

    /// <summary>One line: when, from where, what and how it ended. Never an account, a key or a request body.</summary>
    public void Log(string address, string action, string outcome)
    {
        try
        {
            string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{address}\t{action}\t{outcome}{Environment.NewLine}";
            lock (_logSync)
                File.AppendAllText(LogPath, line, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The log is a record, not a condition of the action.
        }
    }

    /* ---------------- the one-at-a-time rule ---------------- */

    /// <summary>
    /// Runs the check, and if it passes, the work as a job in the background; nothing else of the web or the window runs meanwhile.
    /// Returns the refusal, or the job.
    /// </summary>
    private async Task<(ActionOutcome? Refusal, Job? Job)> StartJobAsync(string kind, string address, int total,
        Func<Task<ActionOutcome?>> check, Func<Job, Task<string>> work)
    {
        if (!await _gate.WaitAsync(0))
            return (ActionOutcome.Refused("busy", "Another action is running; wait for it to end."), null);
        try
        {
            string? busy = await _window.BusyReasonAsync();
            if (busy != null)
            {
                _gate.Release();
                return (ActionOutcome.Refused("window-busy", busy), null);
            }

            ActionOutcome? refusal = await check();
            if (refusal != null)
            {
                _gate.Release();
                Log(address, kind, "refused: " + refusal.Code);
                return (refusal, null);
            }
        }
        catch
        {
            _gate.Release();
            throw;
        }

        Job job = Jobs.Start(kind, total);
        _ = Task.Run(async () =>
        {
            try
            {
                string message = await work(job);
                Jobs.Finish(job, true, message);
                Log(address, kind, "done");
            }
            catch (Exception ex)
            {
                Jobs.Finish(job, false, Trim(ex.Message));
                Log(address, kind, "failed");
            }
            finally
            {
                _gate.Release();
            }
        });
        return (null, job);
    }

    /// <summary>A quick action that answers at once, still one at a time and still checked against the window.</summary>
    private async Task<ActionOutcome> RunNowAsync(string kind, string address, Func<ActionOutcome?> check, Func<Task<string>> work)
    {
        if (!await _gate.WaitAsync(0))
            return ActionOutcome.Refused("busy", "Another action is running; wait for it to end.");
        try
        {
            string? busy = await _window.BusyReasonAsync();
            if (busy != null)
                return ActionOutcome.Refused("window-busy", busy);
            ActionOutcome? refusal = check();
            if (refusal != null)
            {
                Log(address, kind, "refused: " + refusal.Code);
                return refusal;
            }

            string message = await work();
            Log(address, kind, "done");
            return ActionOutcome.Done(message);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or InvalidDataException
                                       or System.Data.SQLite.SQLiteException)
        {
            Log(address, kind, "failed");
            return ActionOutcome.Refused("failed", Trim(ex.Message));
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string Trim(string text) => text.Length <= 300 ? text : text[..300];

    private BotRow? FindBot(long id) => CurrentPicture()?.Snapshot.Bots.FirstOrDefault(bot => bot.BotId == id);

    private static readonly ActionOutcome NoPicture = ActionOutcome.Refused("no-picture", "Press REFRESH first: there is no picture of the world yet.");

    /* ---------------- the server ---------------- */

    public Task<(ActionOutcome? Refusal, Job? Job)> StartServerAsync(string address, bool ignoreLowMemory) =>
        StartJobAsync("server.start", address, 0, () =>
        {
            if (_server.OwnsRunningServer || _server.IsRunningOrPresent())
                return Task.FromResult<ActionOutcome?>(ActionOutcome.Refused("server-running", "The server is already running or starting."));
            if (!File.Exists(_install.ServerExecutable))
                return Task.FromResult<ActionOutcome?>(ActionOutcome.Refused("server-missing", "The compiled server package is missing."));
            try { BotGoalSettings.Load(Path.Combine(_install.ServerDirectory, BotGoalSettings.FileName)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
            {
                return Task.FromResult<ActionOutcome?>(ActionOutcome.Refused("goals-invalid", "Correct Bot Goals Setting before starting: " + Trim(ex.Message)));
            }

            double gb = _window.AvailableMemoryGb();
            if (gb < 4 && !ignoreLowMemory)
                return Task.FromResult<ActionOutcome?>(ActionOutcome.Refused("low-memory",
                    $"Only {gb:F1} GB of memory is available. Close some programs, or repeat with ignoreLowMemory."));
            return Task.FromResult<ActionOutcome?>(null);
        }, async _ =>
        {
            _server.Start();
            await _window.ServerStartingAsync();
            await _window.RefreshAsync();
            return "The server is starting.";
        });

    public Task<(ActionOutcome? Refusal, Job? Job)> StopServerAsync(string address, bool force) =>
        StartJobAsync("server.stop", address, 0, async () =>
        {
            if (!_server.IsRunningOrPresent())
                return ActionOutcome.Refused("server-stopped", "The server is not running.");
            // The code and the field keep their old names: the web app and its clients use them. "Not started here" now means
            // "does not answer on its control pipe" (a build from before the pipe, another program, or still loading).
            if (!force && !await _server.CanStopCleanlyAsync())
                return ActionOutcome.Refused("not-started-here",
                    "This server does not answer on its control pipe (a build from before the pipe, another program, or it is still loading the world), " +
                    "so it cannot be asked to exit cleanly; closing it can lose the last minutes of progress. " +
                    "Repeat with forceIfNotStartedHere and confirmForce to close that exact process.");
            return null;
        }, async _ =>
        {
            if (force || await _server.CanStopCleanlyAsync())
                await _window.ServerStoppingAsync();
            StopOutcome outcome = await _server.StopAsync(() => force);
            await _window.RefreshAsync();
            return outcome switch
            {
                StopOutcome.Stopped => "The server stopped.",
                StopOutcome.Nothing => "There was nothing to stop.",
                StopOutcome.StillShuttingDown => throw new InvalidOperationException("The server is still shutting down. It has not been force-closed."),
                _ => throw new InvalidOperationException("The server process has not exited yet."),
            };
        });

    /* ---------------- the bots ---------------- */

    public Task<(ActionOutcome? Refusal, Job? Job)> CreateBotsAsync(string address, string realm, int count, int level) =>
        StartJobAsync("bots.create", address, count, () =>
            Task.FromResult<ActionOutcome?>(WebAdmin.ValidateCreate(realm, count, level) is { } why ? ActionOutcome.Invalid(why) : null),
            async _ =>
            {
                IReadOnlyList<BotCharacterGenerator.Identity> created =
                    await Task.Run(() => _roster.Generate(WebAdmin.RealmId(realm), count, level));
                await _window.RefreshAsync();
                int stealth = created.Count(identity => BotCharacterGenerator.IsStealthClass(identity.ClassId));
                return $"Created {created.Count} level {level} {realm} characters ({count} requested, {stealth} stealth for the realm's 3% quota). They are queued for staggered login.";
            });

    /// <summary>The desktop's ADD BOTS with a chosen class: exactly COUNT bots of that class and level (owner 2026-12-12).</summary>
    public Task<(ActionOutcome? Refusal, Job? Job)> CreateBotsSpecificAsync(string address, string realm, int classId, int count, int level) =>
        StartJobAsync("bots.create", address, count, () =>
            Task.FromResult<ActionOutcome?>(WebAdmin.ValidateCreateSpecific(realm, classId, count, level) is { } why ? ActionOutcome.Invalid(why) : null),
            async _ =>
            {
                int realmId = WebAdmin.RealmId(realm);
                IReadOnlyList<BotCharacterGenerator.Identity> created =
                    await Task.Run(() => _roster.GenerateSpecific(realmId, classId, level, count));
                await _window.RefreshAsync();
                string className = BotCharacterGenerator.ClassNameOf(realmId, classId) ?? "the chosen class";
                return $"Created {created.Count} level {level} {realm} {className} characters. They are queued for staggered login.";
            });

    public Task<(ActionOutcome? Refusal, Job? Job)> DeleteBotAsync(string address, long id) =>
        StartJobAsync("bots.delete", address, 1, () =>
        {
            if (CurrentPicture() == null) return Task.FromResult<ActionOutcome?>(NoPicture);
            BotRow? bot = FindBot(id);
            if (bot == null) return Task.FromResult<ActionOutcome?>(ActionOutcome.NotFound("No bot has this id."));
            if (!bot.CanDelete || bot.DeletionQueued && _server.IsRunningOrPresent())
                return Task.FromResult<ActionOutcome?>(ActionOutcome.Refused("not-deletable", "This bot cannot be deleted now."));
            return Task.FromResult<ActionOutcome?>(null);
        }, async _ =>
        {
            bool queued = await Task.Run(() => _roster.DeleteBot(id));
            await _window.RefreshAsync();
            return queued ? "The bot was marked for deletion; the server removes it, then its data."
                : "The bot and all its owned data were permanently deleted.";
        });

    public Task<(ActionOutcome? Refusal, Job? Job)> DeleteAllBotsAsync(string address)
    {
        int total = 0;
        return StartJobAsync("bots.delete-all", address, 0, () =>
        {
            Picture? picture = CurrentPicture();
            if (picture == null) return Task.FromResult<ActionOutcome?>(NoPicture);
            bool running = _server.IsRunningOrPresent();
            total = picture.Snapshot.Bots.Count(bot => bot.BotId.HasValue && (!bot.DeletionQueued || !running));
            return Task.FromResult<ActionOutcome?>(total <= 0 ? ActionOutcome.Refused("no-bots", "There is no bot to delete.") : null);
        }, async _ =>
        {
            bool queued = await Task.Run(() => _roster.DeleteAllBots());
            await _window.RefreshAsync();
            return queued ? "All bots were marked for deletion; the server removes each one, then its data."
                : "All bots and their owned data were permanently deleted.";
        });
    }

    /// <summary>The desktop's DELETE MATCHING: every bot of a level and/or class, with the same queued/immediate rule (owner 2026-12-12).</summary>
    public Task<(ActionOutcome? Refusal, Job? Job)> DeleteMatchingBotsAsync(string address, int? level, int? classId) =>
        StartJobAsync("bots.delete-matching", address, 0, () =>
        {
            if (CurrentPicture() == null) return Task.FromResult<ActionOutcome?>(NoPicture);
            if (WebAdmin.ValidateDeleteMatching(level, classId) is { } why) return Task.FromResult<ActionOutcome?>(ActionOutcome.Invalid(why));
            return Task.Run(() =>
            {
                try
                {
                    int count = _roster.CountMatchingBots(level, classId);
                    return (ActionOutcome?)(count <= 0
                        ? ActionOutcome.Refused("no-bots", "No bot matches the selected level and class.")
                        : null);
                }
                catch (Exception)
                {
                    return (ActionOutcome?)ActionOutcome.Refused("count-failed", "The bots that match could not be counted.");
                }
            });
        }, async _ =>
        {
            (int deleted, bool queued) = await Task.Run(() => _roster.DeleteMatchingBots(level, classId));
            await _window.RefreshAsync();
            return queued
                ? $"{deleted} bot characters were marked for permanent deletion; the running server removes each one, then its data."
                : $"{deleted} bot characters and all of their owned data were permanently deleted.";
        });

    public Task<(ActionOutcome? Refusal, Job? Job)> TeleportAsync(string address, long id) =>
        StartJobAsync("bots.teleport", address, 1, () =>
        {
            if (CurrentPicture() == null) return Task.FromResult<ActionOutcome?>(NoPicture);
            BotRow? bot = FindBot(id);
            if (bot == null) return Task.FromResult<ActionOutcome?>(ActionOutcome.NotFound("No bot has this id."));
            if (!bot.IsOnline || bot.DeletionQueued || !_server.IsListening())
                return Task.FromResult<ActionOutcome?>(ActionOutcome.Refused("not-online", "The server and the bot must both be online."));
            return Task.FromResult<ActionOutcome?>(null);
        }, _ =>
        {
            string account = PortableCredentials.ReadOrCreate(_install.Runtime).Account;
            return Task.Run(() =>
            {
                _roster.QueueTeleport(id, account);
                return $"Teleport requested: the logged-in character moves to {FindBot(id)?.Name ?? "the bot"}.";
            });
        });

    /* ---------------- events ---------------- */

    /// <summary>The objective an event action is for, and why it cannot run now (null when it can).</summary>
    public (RvrObjective? Objective, ActionOutcome? Refusal) CheckEvent(string action, string id)
    {
        Picture? picture = CurrentPicture();
        if (picture == null) return (null, NoPicture);
        RvrWorldSnapshot? world = picture.Snapshot.RvrWorld;
        RvrObjective? target = world?.Objectives.FirstOrDefault(item => item.Id == id);
        if (target == null) return (null, ActionOutcome.NotFound("No event has this id."));
        if (!WebAdmin.EventActions.Contains(action)) return (null, ActionOutcome.Invalid("Unknown event action."));
        if (world!.Running != true || !picture.Snapshot.ServerState.Equals("Running", StringComparison.OrdinalIgnoreCase))
            return (target, ActionOutcome.Refused("server-not-running", "The server must be running."));
        if (target.IsCatalogOnly || target.Kind == "Relic" || string.IsNullOrEmpty(target.Id))
            return (target, ActionOutcome.Refused("not-controllable", "This event cannot be controlled."));
        if (action == "stop" && !RelicRaidStatus.CanStop(target.Kind, target.State, target.IsActiveEvent))
            return (target, ActionOutcome.Refused("not-active", "Only a running expedition or relic raid can be stopped."));
        return (target, null);
    }

    public Task<(ActionOutcome? Refusal, Job? Job)> EventAsync(string address, string action, string id, int actingRealm) =>
        StartJobAsync("events." + action, address, 1, () => Task.FromResult(CheckEvent(action, id).Refusal), async _ =>
        {
            (bool? success, string message) = await RealmEventCommands.SendAsync(_install, action, id, actingRealm,
                confirmed: action is "reset-cooldown" or "stop");
            if (success == true) return "Applied: " + message;
            throw new InvalidOperationException(success == false ? "Not applied: " + message : message);
        });

    /* ---------------- settings, resets and records ---------------- */

    public Task<ActionOutcome> SaveOptionsAsync(string address, OptionsDto o) =>
        RunNowAsync("options.save", address, () =>
        {
            if (WebAdmin.ValidateOptions(o) is { } why) return ActionOutcome.Invalid(why);
            return _server.IsRunningOrPresent()
                ? ActionOutcome.Refused("server-running", "The options are saved only with the server fully stopped.") : null;
        }, async () =>
        {
            await Task.Run(() =>
            {
                _settings.PersistXpRate("xp_rate", o.PlayerXpRate);
                _settings.PersistXpRate("bot_xp_rate", o.BotXpRate);
                if (o.BotRr3RpRate is double botRr3RpRate)
                    _settings.PersistBotRr3RpRate(botRr3RpRate);
                _settings.PersistGm(o.MakeMeGm);
                _settings.PersistAnnouncements(o.RvrAnnouncements, o.PveAnnouncements);
                _settings.PersistAutoFace(o.AutoFace);
                _settings.PersistFairplay(o.FairplayMode);
                if (o.DisableWinterEvent is bool disableWinterEvent)
                    _settings.PersistDisableWinterEvent(disableWinterEvent);
                _settings.PersistMapBots(o.SendAlliedBots, o.SendEnemyBots);
                _settings.PersistLoginRange(o.LoginMinimumLevel, o.LoginMaximumLevel);
                _settings.PersistStartupRamp(o.StartupRampMinutes);
                if (o.ClientVisibilityDistance is int clientVisibilityDistance)
                    _settings.PersistClientVisibilityDistance(clientVisibilityDistance);
                _settings.PersistRegenModifier("mana_regen_amount_modifier", o.ManaRegenModifier);
                _settings.PersistRegenModifier("endurance_regen_amount_modifier", o.EnduranceRegenModifier);
                if (o.RelicRaidAttackers is int attackers && o.RelicRaidDefenders is int defenders &&
                    o.RelicRaidThirdRealm is int thirdRealm && o.RelicRaidMusterMissingGroups is int missing &&
                    o.DragonRaidAttackers is int dragon)
                    _settings.PersistRelicRaidNumbers(attackers, defenders, thirdRealm, missing, dragon);
                if (o.DragonAttackDamageCap is int dragonDamageCap)
                    _settings.PersistDragonAttackDamageCap(dragonDamageCap);
            });
            await _window.RefreshAsync();
            return "The options were saved; they are used at the next server startup.";
        });

    /* ---------------- client GM access ---------------- */

    /// <summary>
    /// Whether the client may turn its account into a GM. It needs the web actions switch on and the account configured in the
    /// desktop Options; the server account is used when the setting is empty. The account must exist and be offline.
    /// </summary>
    public GmAccessStatus GmStatus(string? account, WebSettings webSettings)
    {
        if (!webSettings.ActionsEnabled)
            return new(false, false, false, "The web actions are off in the server dashboard's options.");

        string allowed = WebAdmin.ResolveGmAccount(webSettings.GmAccount, ServerAccountOrEmpty());
        if (allowed.Length == 0)
            return new(false, false, false, "The client GM account is not configured on the server.");
        if (!WebAdmin.IsGmAccount(account, allowed))
            return new(false, false, false, "This account is not the client GM account. Set it in the server dashboard's Options tab.");

        try
        {
            GmAccessStore.AccountRow? row = _gmAccess.Read(account!.Trim());
            if (row == null)
                return new(true, false, false, "The account does not exist yet. Enter the game once, then try again.");
            bool online = IsAccountOnline(_gmAccess.CharacterNames(account!.Trim()));
            return new(true, row.PrivLevel >= 2, online,
                online ? "The account is online. Close the game and wait for the logout." : string.Empty);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException
                                       or System.Data.SQLite.SQLiteException)
        {
            return new(false, false, false, "The dashboard cannot read the account now: " + Trim(ex.Message));
        }
    }

    public Task<ActionOutcome> SetGmAsync(string address, GmAccessRequest request, WebSettings webSettings)
    {
        string account = (request.Account ?? string.Empty).Trim();
        return RunNowAsync("gm-access", address, () =>
        {
            if (!webSettings.ActionsEnabled)
                return ActionOutcome.Refused("actions-off", "The web actions are off in the server dashboard's options.");
            if (account.Length == 0)
                return ActionOutcome.Invalid("Send the account.");

            string allowed = WebAdmin.ResolveGmAccount(webSettings.GmAccount, ServerAccountOrEmpty());
            if (allowed.Length == 0 || !WebAdmin.IsGmAccount(account, allowed))
                return ActionOutcome.Refused("gm-not-allowed", "This account is not the client GM account.");

            GmAccessStore.AccountRow? row = _gmAccess.Read(account);
            if (row == null)
                return ActionOutcome.NotFound("The account does not exist yet; enter the game once, then try again.");
            if (IsAccountOnline(_gmAccess.CharacterNames(account)))
                return ActionOutcome.Refused("account-online", "The account is online; close the game and wait for the logout.");
            return null;
        }, async () =>
        {
            bool serverAccount = WebAdmin.IsGmAccount(account, ServerAccountOrEmpty());
            await Task.Run(() => _gmAccess.Set(account, request.Enabled, serverAccount));
            return request.Enabled
                ? "GM access is on for the client account."
                : "GM access is off for the client account.";
        });
    }

    private string ServerAccountOrEmpty()
    {
        try { return PortableCredentials.ReadOrCreate(_install.Runtime).Account.Trim(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return string.Empty; }
    }

    private bool IsAccountOnline(IReadOnlyCollection<string> characterNames)
    {
        if (characterNames.Count == 0 || CurrentPicture()?.Snapshot.MapPoints is not { } points)
            return false;
        return points.Any(point => point.Kind == "player" &&
            characterNames.Contains(point.Name, StringComparer.OrdinalIgnoreCase));
    }

    public Task<ActionOutcome> SaveGoalsAsync(string address, GoalsDto g) =>
        RunNowAsync("goals.save", address, () =>
        {
            if (!_server.IsFullyStopped()) return ActionOutcome.Refused("server-running", "The bot goals are saved only with the server fully stopped.");
            return null;
        }, async () =>
        {
            static BotGoalWeights Weights(GoalWeightsDto w) => new(w.SoloPve, w.GroupPve, w.Rvr, w.Battlegrounds);
            var settings = new BotGoalSettings
            {
                Levels1To14 = Weights(g.Levels1To14),
                Levels15To19 = Weights(g.Levels15To19),
                Levels20To24 = Weights(g.Levels20To24),
                Levels25To29 = Weights(g.Levels25To29),
                Levels30To35 = Weights(g.Levels30To35),
                Levels36To49 = Weights(g.Levels36To49),
                Level50 = Weights(g.Level50),
            };
            await Task.Run(() => settings.Save(Path.Combine(_install.ServerDirectory, BotGoalSettings.FileName), _server.IsFullyStopped));
            await _window.RefreshAsync();
            return "The bot goals were saved.";
        });

    public Task<ActionOutcome> SavePopulationSettingsAsync(string address, PopulationSettingsDto p) =>
        RunNowAsync("population.save", address, () =>
        {
            if (WebAdmin.ValidatePopulationSettings(p) is { } why) return ActionOutcome.Invalid(why);
            return !_server.IsFullyStopped()
                ? ActionOutcome.Refused("server-running", "The auto population settings are saved only with the server fully stopped.")
                : null;
        }, async () =>
        {
            var settings = new PopulationSettings
            {
                Enabled = p.Enabled,
                TargetPerRealm = p.TargetPerRealm,
                Cap36To49 = p.Cap36To49,
                Cap50 = p.Cap50,
                TotalCap = p.TotalCap,
                CreationMinutes = p.CreationMinutes,
                CreationBatch = p.CreationBatch,
                CapMinutes = p.CapMinutes,
                // A request without the field (an older page) keeps the saved maximum instead of deleting every parked bot.
                MaxParkedPerBand = p.MaxParkedPerBand ?? PopulationSettings.Load(_install.Database).MaxParkedPerBand,
            };
            await Task.Run(() => settings.Save(_install.Database, _server.IsFullyStopped));
            await _window.PopulationSettingsChangedAsync();
            await _window.RefreshAsync();
            return "The auto population settings were saved.";
        });

    public Task<(ActionOutcome? Refusal, Job? Job)> ResetKeepsAsync(string address) =>
        StartJobAsync("keeps.reset", address, 1, () => Task.FromResult<ActionOutcome?>(!_server.IsFullyStopped()
            ? ActionOutcome.Refused("server-running", "Stop the server completely before resetting keeps and relics.") : null), async _ =>
        {
            var result = await Task.Run(() => KeepRelicReset.Apply(_install.Database,
                Path.Combine(_install.Runtime, "data", "keep-relic-reset-backups"), _server.IsFullyStopped));
            _web.NoteKeepRelicReset(result.UpdatedUtc);
            await _window.NoteKeepRelicResetAsync(result.UpdatedUtc);
            await _window.RefreshAsync();
            return $"Reset complete: {result.Keeps} keeps and {result.Relics} relics. Start the server to load the restored ownership.";
        });

    public Task<ActionOutcome> DeleteRecordsAsync(string address) =>
        RunNowAsync("records.delete-all", address, () => null, async () =>
        {
            int deleted = await Task.Run(() => RealmEventRecordStore.DeleteAll(_install.EventRecords));
            return $"Deleted {deleted:N0} records. Game data was not changed.";
        });
}
