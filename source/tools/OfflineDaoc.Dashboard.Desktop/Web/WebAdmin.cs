#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>
/// The rules of the web actions (owner 2026-11-18, phase 2) that need no window or server to be tested: the key, the confirm texts and the
/// values each action accepts. They are the dashboard's own limits (the realm buttons make 8 or 80 bots of level 1 or 50, the XP
/// selector offers five rates, and so on).
/// </summary>
internal static class WebAdmin
{
    public const string ConfirmStopServer = "STOP-SERVER", ConfirmForceClose = "FORCE-CLOSE-SERVER",
        ConfirmDeleteAllBots = "DELETE-ALL-BOTS", ConfirmResetKeeps = "RESET-KEEPS-RELICS", ConfirmDeleteRecords = "DELETE-ALL-RECORDS",
        ConfirmStopEvent = "STOP-EVENT", ConfirmResetCooldown = "RESET-COOLDOWN", ConfirmForceExpedition = "FORCE-EXPEDITION",
        ConfirmRelicRaid = "RELIC-RAID", ConfirmDragonRaid = "DRAGON-RAID";

    /// <summary>The key is at least this long (a generated one is 43 characters).</summary>
    public const int MinimumKeyLength = 32;

    public static readonly int[] XpRates = [1, 2, 3, 5, 10];
    public static readonly int[] BatchSizes = [8, 80];
    public static readonly int[] StartLevels = [1, 50];
    public static readonly string[] Realms = ["Albion", "Midgard", "Hibernia"];

    /// <summary>A random key: 32 random bytes in URL-safe base64, 43 characters.</summary>
    public static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The key a request brought against the one saved: compared in constant time, and never true for an empty or short key.</summary>
    public static bool KeyMatches(string? supplied, string? expected)
    {
        if (string.IsNullOrEmpty(supplied) || string.IsNullOrEmpty(expected) || expected.Length < MinimumKeyLength)
            return false;
        byte[] a = Encoding.UTF8.GetBytes(supplied), b = Encoding.UTF8.GetBytes(expected);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    /// <summary>The actions work only with the service on, the actions switch on and a key made.</summary>
    public static bool ActionsAllowed(bool serviceEnabled, bool actionsEnabled, string? key) =>
        serviceEnabled && actionsEnabled && key is { Length: >= MinimumKeyLength };

    public static bool ConfirmOk(string? supplied, string expected) => string.Equals(supplied?.Trim(), expected, StringComparison.Ordinal);

    /// <summary>The realm number the game uses (1 Albion, 2 Midgard, 3 Hibernia), or 0.</summary>
    public static int RealmId(string? realm) => Array.FindIndex(Realms, name => name.Equals(realm, StringComparison.OrdinalIgnoreCase)) + 1;

    /// <summary>Why a "create bots" request is refused, or null.</summary>
    public static string? ValidateCreate(string? realm, int count, int level)
    {
        if (RealmId(realm) == 0) return "The realm must be Albion, Midgard or Hibernia.";
        if (!BatchSizes.Contains(count)) return "The count must be 8 or 80.";
        if (!StartLevels.Contains(level)) return "The level must be 1 or 50.";
        return null;
    }

    public static readonly string[] EventActions = ["start", "reset-cooldown", "stop"];

    /// <summary>The confirm text an event action needs ("" when none): the dashboard asks before a forced expedition, a stop and a cooldown reset.</summary>
    public static string EventConfirmation(string action, string kind) => action switch
    {
        "stop" => ConfirmStopEvent,
        "reset-cooldown" => ConfirmResetCooldown,
        "start" when kind == "Dragon" => ConfirmDragonRaid,
        "start" when kind is "Epic dungeon" or "Neutral raid" => ConfirmForceExpedition,
        "start" when kind == "Relic keep" => ConfirmRelicRaid,
        _ => string.Empty,
    };

    /// <summary>
    /// The account the client window may turn into a GM: the one configured in the options, or the server's own account when the
    /// setting is empty. The server account is used so that a single-computer installation needs no setting.
    /// </summary>
    public static string ResolveGmAccount(string? configured, string? serverAccount) =>
        string.IsNullOrWhiteSpace(configured) ? (serverAccount ?? string.Empty).Trim() : configured.Trim();

    /// <summary>Whether an account is the one client GM account (case-insensitive).</summary>
    public static bool IsGmAccount(string? account, string? allowedAccount) =>
        !string.IsNullOrWhiteSpace(account) && !string.IsNullOrWhiteSpace(allowedAccount) &&
        string.Equals(account.Trim(), allowedAccount.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Why an auto-population request is refused, or null. The ranges are the dashboard's own.</summary>
    public static string? ValidatePopulationSettings(PopulationSettingsDto p)
    {
        if (p.TargetPerRealm is < 0 or > 1000) return "The 1–14 target must be 0 to 1000.";
        if (p.Cap36To49 is < 0 or > 10_000) return "The 36–49 cap must be 0 to 10000.";
        if (p.Cap50 is < 0 or > 10_000) return "The 50 cap must be 0 to 10000.";
        if (p.TotalCap is < 0 or > 1_000_000) return "The total database cap must be 0 to 1,000,000.";
        if (p.CreationMinutes is < 1 or > 1440) return "The creation interval must be 1 to 1440 minutes.";
        if (p.CreationBatch is < 1 or > 80) return "The creation batch must be 1 to 80.";
        if (p.CapMinutes is < 1 or > 60) return "The cap check must be 1 to 60 minutes.";
        return null;
    }

    /// <summary>Why an options request is refused, or null. The ranges are the dashboard's own.</summary>
    public static string? ValidateOptions(OptionsDto o)
    {
        if (!XpRates.Contains((int)o.PlayerXpRate) || o.PlayerXpRate != (int)o.PlayerXpRate) return "The player XP rate must be 1, 2, 3, 5 or 10.";
        if (!XpRates.Contains((int)o.BotXpRate) || o.BotXpRate != (int)o.BotXpRate) return "The bot XP rate must be 1, 2, 3, 5 or 10.";
        if (o.LoginMinimumLevel is < 1 or > 50) return "The login minimum level must be 1 to 50.";
        if (o.LoginMaximumLevel is < 0 or > 50) return "The login maximum level must be 0 to 50 (0 is no limit).";
        if (o.LoginMaximumLevel != 0 && o.LoginMaximumLevel < o.LoginMinimumLevel) return "The login maximum level cannot be below the minimum.";
        if (o.StartupRampMinutes is < 0 or > 60) return "The startup ramp must be 0 to 60 minutes.";
        if (o.ClientVisibilityDistance is < 6000 or > 12000) return "The client visibility distance must be 6000 to 12000.";
        if (!(o.ManaRegenModifier is >= 0.1 and <= 50)) return "The mana regeneration multiplier must be 0.1 to 50.";
        if (!(o.EnduranceRegenModifier is >= 0.1 and <= 50)) return "The endurance regeneration multiplier must be 0.1 to 50.";
        if (o.BotRr3RpRate is double botRr3RpRate && !(botRr3RpRate is >= 0 and <= 1))
            return "The autonomous bot realm point rate must be 0 to 1.";
        return null;
    }
}

/// <summary>
/// Wrong keys from one address are counted: after <see cref="MaximumFailures"/> within <see cref="WindowMilliseconds"/> the address is refused
/// for the rest of the window, so the key cannot be guessed by trying.
/// </summary>
internal sealed class FailureThrottle
{
    public const int MaximumFailures = 5;
    public const long WindowMilliseconds = 5 * 60_000;

    private readonly object _sync = new();
    private readonly Dictionary<string, List<long>> _failures = new();

    public bool IsBlocked(string address, long now)
    {
        lock (_sync)
            return Recent(address, now).Count >= MaximumFailures;
    }

    public void Failed(string address, long now)
    {
        lock (_sync)
            Recent(address, now).Add(now);
    }

    public void Succeeded(string address)
    {
        lock (_sync)
            _failures.Remove(address);
    }

    private List<long> Recent(string address, long now)
    {
        if (!_failures.TryGetValue(address, out List<long>? list))
            _failures[address] = list = [];
        list.RemoveAll(time => now - time >= WindowMilliseconds);
        return list;
    }
}

/// <summary>A queued action and how far it got (<c>GET /jobs/{id}</c>).</summary>
internal sealed class Job
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Kind { get; init; } = string.Empty;
    public string State { get; set; } = "queued";
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
    public DateTime? FinishedUtc { get; set; }
    public int Done { get; set; }
    public int Total { get; set; }
    public string? Message { get; set; }
}

/// <summary>The last actions' jobs, in memory (the newest <see cref="Keep"/> are kept).</summary>
internal sealed class JobRegistry
{
    public const int Keep = 50;

    private readonly object _sync = new();
    private readonly List<Job> _jobs = [];

    public Job Start(string kind, int total = 0)
    {
        var job = new Job { Kind = kind, State = "running", Total = total };
        lock (_sync)
        {
            _jobs.Add(job);
            if (_jobs.Count > Keep)
                _jobs.RemoveAt(0);
        }
        return job;
    }

    public void Finish(Job job, bool ok, string? message)
    {
        lock (_sync)
        {
            job.State = ok ? "done" : "failed";
            job.Message = message;
            job.FinishedUtc = DateTime.UtcNow;
            if (ok) job.Done = job.Total;
        }
    }

    public Job? Find(string id)
    {
        lock (_sync)
            return _jobs.FirstOrDefault(job => job.Id == id);
    }

    public int Count
    {
        get { lock (_sync) return _jobs.Count; }
    }
}
