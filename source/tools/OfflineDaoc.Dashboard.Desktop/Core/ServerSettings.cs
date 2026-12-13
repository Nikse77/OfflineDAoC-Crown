using System.Data.SQLite;
using System.Globalization;
using System.IO;
using OfflineDaoc.Launcher;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// The options the launcher's Options tab saves into the world database. The server reads them once at
/// startup, so every write first proves that no server of this installation is alive.
/// </summary>
internal sealed class ServerSettings
{
    private readonly Install _install;
    private readonly ServerControl _server;

    public ServerSettings(Install install, ServerControl server)
    {
        _install = install;
        _server = server;
    }

    private SQLiteConnection Open()
    {
        if (_server.IsRunningOrPresent())
            throw new InvalidOperationException("The server must be fully stopped.");
        if (!File.Exists(_install.Database))
            throw new InvalidOperationException("The prepared world database is missing.");
        return Sql.OpenWritable(_install.Database);
    }

    public void PersistXpRate(string key, double multiplier)
    {
        if (key is not ("xp_rate" or "bot_xp_rate") || multiplier is not (1 or 2 or 3 or 5 or 10))
            throw new InvalidOperationException("Unsupported experience-rate selection.");
        if (_server.IsRunningOrPresent())
            throw new InvalidOperationException("The server started before the rate could be saved. Stop it and try again.");

        string stored = multiplier.ToString("0.###", CultureInfo.InvariantCulture);
        string description = key == "xp_rate"
            ? "Real player character experience rate selected in the Offline DAoC launcher."
            : "Autonomous player-bot experience rate selected in the Offline DAoC launcher.";
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO ServerProperty (Category, `Key`, Description, DefaultValue, Value, LastTimeRowUpdated, ServerProperty_ID)
            VALUES ('rates', @key, @description, '1', @value, @updated, @id)
            ON CONFLICT(`Key`) DO UPDATE SET
                Value=excluded.Value,
                LastTimeRowUpdated=excluded.LastTimeRowUpdated
            """;
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@description", description);
        command.Parameters.AddWithValue("@value", stored);
        command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("O"));
        // ServerProperty_ID has a unique index: an empty id on a second new row would fail with a UNIQUE constraint error.
        command.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    /// <summary>Server property rates/bot_rr3_rp_rate (default 0.25): realm points for autonomous gamebots from 3L0 upward.</summary>
    public void PersistBotRr3RpRate(double rate)
    {
        if (!double.IsFinite(rate) || rate is < 0 or > 1)
            throw new InvalidOperationException("The autonomous bot realm point rate must be 0 to 1.");
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ServerProperty (Category, `Key`, Description, DefaultValue, Value, LastTimeRowUpdated, ServerProperty_ID)
            VALUES ('rates', 'bot_rr3_rp_rate', @description, '0.25', @value, @updated, @id)
            ON CONFLICT(`Key`) DO UPDATE SET
                Value=excluded.Value,
                LastTimeRowUpdated=excluded.LastTimeRowUpdated
            """;
        command.Parameters.AddWithValue("@description",
            "Realm point rate for autonomous gamebots from realm rank 3L0 upward (0 = none, 0.25 = one quarter, 1 = normal), set in the dashboard. Players, companions and bots below 3L0 are unaffected.");
        command.Parameters.AddWithValue("@value", rate.ToString("0.###", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
        command.ExecuteNonQuery();
    }

    public void PersistLoginRange(int minimum, int maximum)
    {
        if (minimum < 1 || minimum > 50 || maximum < 0 || maximum > 50 || maximum != 0 && maximum < minimum)
            throw new InvalidOperationException("The login level range is not valid.");
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        foreach ((string key, int value, string description, string defaultValue) in new[]
        {
            ("login_minimum_level", minimum, "Lowest level a gamebot may have to enter the world at login (Offline DAoC launcher).", "1"),
            ("login_maximum_level", maximum, "Highest level a gamebot may have to enter the world at login; 0 means no upper limit (Offline DAoC launcher).", "0"),
        })
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO ServerProperty (Category, `Key`, Description, DefaultValue, Value, LastTimeRowUpdated, ServerProperty_ID)
                VALUES ('autonomous_population', @key, @description, @default, @value, @updated, @id)
                ON CONFLICT(`Key`) DO UPDATE SET
                    Value=excluded.Value,
                    LastTimeRowUpdated=excluded.LastTimeRowUpdated
                """;
            command.Parameters.AddWithValue("@key", key);
            command.Parameters.AddWithValue("@description", description);
            command.Parameters.AddWithValue("@default", defaultValue);
            // ServerProperty_ID has a unique index: an empty id on a second new row fails with a UNIQUE constraint error.
            command.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
            command.Parameters.AddWithValue("@value", value.ToString(CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("O"));
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public void PersistStartupRamp(int minutes)
    {
        if (minutes < 0 || minutes > 60)
            throw new InvalidOperationException("The startup ramp is not valid.");
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ServerProperty (Category, `Key`, Description, DefaultValue, Value, LastTimeRowUpdated, ServerProperty_ID)
            VALUES ('autonomous_population', 'startup_ramp_minutes', @description, '15', @value, @updated, @id)
            ON CONFLICT(`Key`) DO UPDATE SET
                Value=excluded.Value,
                LastTimeRowUpdated=excluded.LastTimeRowUpdated
            """;
        command.Parameters.AddWithValue("@description", "Startup ramp duration in minutes for 2,000 bots or more (Offline DAoC launcher).");
        command.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
        command.Parameters.AddWithValue("@value", minutes.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    // Two switches (owner 2026-10-07): RvR and battleground, and PvE realm events, both default on. The single
    // game_wide_announcements switch they replace is removed.
    public void PersistAnnouncements(bool rvr, bool pve)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO ServerProperty (Category, `Key`, Description, DefaultValue, Value, LastTimeRowUpdated, ServerProperty_ID)
            VALUES ('autonomous', @key, @description, 'True', @value, @updated, @id)
            ON CONFLICT(`Key`) DO UPDATE SET
                Value=excluded.Value,
                LastTimeRowUpdated=excluded.LastTimeRowUpdated
            """;
        var key = command.Parameters.AddWithValue("@key", "");
        var description = command.Parameters.AddWithValue("@description", "");
        var value = command.Parameters.AddWithValue("@value", "");
        var rowId = command.Parameters.AddWithValue("@id", "");
        command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("O"));
        foreach (var (name, text, on) in new[]
        {
            ("rvr_battleground_announcements", "RvR and battleground announcements (keeps, relics, sieges), set in the Offline DAoC launcher.", rvr),
            ("pve_realm_event_announcements", "PvE realm event announcements (raids forming, raid final bosses), set in the Offline DAoC launcher.", pve),
        })
        {
            key.Value = name;
            description.Value = text;
            value.Value = on ? "True" : "False";
            rowId.Value = Guid.NewGuid().ToString();
            command.ExecuteNonQuery();
        }

        using var retire = connection.CreateCommand();
        retire.Transaction = transaction;
        retire.CommandText = "DELETE FROM ServerProperty WHERE `Key`='game_wide_announcements'";
        retire.ExecuteNonQuery();
        transaction.Commit();
    }

    /// <summary>Server property auto_face (off by default): a player's spells and arrows turn the character to the target first.</summary>
    public void PersistAutoFace(bool enabled)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ServerProperty (Category, `Key`, Description, DefaultValue, Value, LastTimeRowUpdated, ServerProperty_ID)
            VALUES ('controls_automation', 'auto_face', @description, 'False', @value, @updated, @id)
            ON CONFLICT(`Key`) DO UPDATE SET
                Value=excluded.Value,
                LastTimeRowUpdated=excluded.LastTimeRowUpdated
            """;
        command.Parameters.AddWithValue("@description", "A player's spells and arrows turn the character to the target first when it is not in front. Set in the dashboard Options tab or in game with /autoface.");
        command.Parameters.AddWithValue("@value", enabled ? "True" : "False");
        command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
        command.ExecuteNonQuery();
    }

    /// <summary>Server property pvp/fairplay_mode (on by default): parties ignore solos, solos ignore parties not in combat, and a solo that attacks a party in combat may then be attacked by anyone. Read at startup.</summary>
    public void PersistFairplay(bool enabled)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ServerProperty (Category, `Key`, Description, DefaultValue, Value, LastTimeRowUpdated, ServerProperty_ID)
            VALUES ('pvp', 'fairplay_mode', @description, 'True', @value, @updated, @id)
            ON CONFLICT(`Key`) DO UPDATE SET
                Value=excluded.Value,
                LastTimeRowUpdated=excluded.LastTimeRowUpdated
            """;
        command.Parameters.AddWithValue("@description", "Fairplay mode: parties ignore solo players and bots, solos ignore parties that are not in combat, and a solo that attacks a party in combat may then be attacked by anyone. Set in the dashboard Options tab.");
        command.Parameters.AddWithValue("@value", enabled ? "True" : "False");
        command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
        command.ExecuteNonQuery();
    }

    /// <summary>Server property world/disable_winter_event (off by default): the whole Midwinter event behaves as out of season. Read at startup.</summary>
    public void PersistDisableWinterEvent(bool disabled)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ServerProperty (Category, `Key`, Description, DefaultValue, Value, LastTimeRowUpdated, ServerProperty_ID)
            VALUES ('world', 'disable_winter_event', @description, 'False', @value, @updated, @id)
            ON CONFLICT(`Key`) DO UPDATE SET
                Value=excluded.Value,
                LastTimeRowUpdated=excluded.LastTimeRowUpdated
            """;
        command.Parameters.AddWithValue("@description", "Disable the whole Midwinter event (trees, Jack Frost, gifts and Yule helmets) as if the date were outside 8 December - 6 January. Default false.");
        command.Parameters.AddWithValue("@value", disabled ? "True" : "False");
        command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
        command.ExecuteNonQuery();
    }

    /// <summary>Server properties bot_map_allied (default true) and bot_map_enemy (default false): the autonomous bots shown on the minimap and realm map. Read at startup.</summary>
    public void PersistMapBots(bool allied, bool enemy)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO ServerProperty (Category, `Key`, Description, DefaultValue, Value, LastTimeRowUpdated, ServerProperty_ID)
            VALUES ('autonomous', @key, @description, @default, @value, @updated, @id)
            ON CONFLICT(`Key`) DO UPDATE SET
                Value=excluded.Value,
                LastTimeRowUpdated=excluded.LastTimeRowUpdated
            """;
        var key = command.Parameters.AddWithValue("@key", "");
        var description = command.Parameters.AddWithValue("@description", "");
        var defaultValue = command.Parameters.AddWithValue("@default", "");
        var value = command.Parameters.AddWithValue("@value", "");
        var rowId = command.Parameters.AddWithValue("@id", "");
        command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("O"));
        foreach (var (name, text, fallback, on) in new[]
        {
            ("bot_map_allied", "Allied autonomous bots on the minimap and realm map, beyond the player and the player's group (dashboard Options).", "True", allied),
            ("bot_map_enemy", "Enemy autonomous bots on the minimap and realm map; the marker ID carries the bot's realm (dashboard Options).", "False", enemy),
        })
        {
            key.Value = name;
            description.Value = text;
            defaultValue.Value = fallback;
            value.Value = on ? "True" : "False";
            rowId.Value = Guid.NewGuid().ToString();
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>Server properties mana_regen_amount_modifier and endurance_regen_amount_modifier (default 1): a multiplier on the regeneration of every living, read at startup.</summary>
    public void PersistRegenModifier(string key, double multiplier)
    {
        if (key is not ("mana_regen_amount_modifier" or "endurance_regen_amount_modifier") || !(multiplier >= 0.1 && multiplier <= 50))
            throw new InvalidOperationException("Unsupported regeneration modifier.");
        string description = key == "mana_regen_amount_modifier" ? "Mana regen amount modifier" : "Endurance regen amount modifier";
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ServerProperty (Category, `Key`, Description, DefaultValue, Value, LastTimeRowUpdated, ServerProperty_ID)
            VALUES ('rates', @key, @description, '1', @value, @updated, @id)
            ON CONFLICT(`Key`) DO UPDATE SET
                Value=excluded.Value,
                LastTimeRowUpdated=excluded.LastTimeRowUpdated
            """;
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@description", description);
        command.Parameters.AddWithValue("@value", multiplier.ToString("0.###", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
        command.ExecuteNonQuery();
    }

    /// <summary>Server property client_visibility_distance (default 6000): the radius where objects are sent to clients, 6000 to 12000. Read at startup.</summary>
    public void PersistClientVisibilityDistance(int distance)
    {
        if (distance is < 6000 or > 12000)
            throw new InvalidOperationException("The client visibility distance must be 6000 to 12000.");

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ServerProperty (Category, `Key`, Description, DefaultValue, Value, LastTimeRowUpdated, ServerProperty_ID)
            VALUES ('world', 'client_visibility_distance', @description, '6000', @value, @updated, @id)
            ON CONFLICT(`Key`) DO UPDATE SET
                Value=excluded.Value,
                LastTimeRowUpdated=excluded.LastTimeRowUpdated
            """;
        command.Parameters.AddWithValue("@description",
            "Distance within which objects are sent to clients. Gameplay ranges keep using WorldMgr.VISIBILITY_DISTANCE (6000).");
        command.Parameters.AddWithValue("@value", distance.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
        command.ExecuteNonQuery();
    }

    /// <summary>The limits of the relic raid numbers in the Options tab: attackers, defenders, third realm.</summary>
    public const int RelicRaidAttackersMinimum = 8, RelicRaidAttackersMaximum = 240, RelicRaidOthersMaximum = 240;

    /// <summary>The opening-muster tolerance in the Options tab: how many assigned groups may be missing.</summary>
    public const int RaidMusterMissingGroupsMinimum = 0, RaidMusterMissingGroupsMaximum = 10;

    /// <summary>The march leader speed song reduction in the Options tab: a percentage, 0 to 100.</summary>
    public const int RaidMarchLeaderSpeedSongReductionMinimum = 0, RaidMarchLeaderSpeedSongReductionMaximum = 100;

    /// <summary>The dragon damage cap in the Options tab: per hit, 0 disables the cap.</summary>
    public const int DragonAttackDamageCapMinimum = 0, DragonAttackDamageCapMaximum = 10_000;

    /// <summary>Owner 2026-12-07 (relic raid, C8): relic_raid_attackers / relic_raid_defenders / relic_raid_third_realm (80 / 32 / 0). Owner 2026-12-11: raid_muster_missing_groups (2) and dragon_raid_attackers (80). Read at startup.</summary>
    public void PersistRelicRaidNumbers(int attackers, int defenders, int thirdRealm, int musterMissingGroups, int dragonAttackers)
    {
        if (attackers is < RelicRaidAttackersMinimum or > RelicRaidAttackersMaximum ||
            dragonAttackers is < RelicRaidAttackersMinimum or > RelicRaidAttackersMaximum ||
            defenders is < 0 or > RelicRaidOthersMaximum || thirdRealm is < 0 or > RelicRaidOthersMaximum ||
            musterMissingGroups is < RaidMusterMissingGroupsMinimum or > RaidMusterMissingGroupsMaximum)
            throw new InvalidOperationException("Relic and dragon raid attackers must be 8 to 240; defenders and third realm 0 to 240; missing groups at the muster 0 to 10.");

        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        foreach (var (key, defaultValue, value, description) in new[]
                 {
                     ("relic_raid_attackers", "80", attackers, "Relic raid: level-50 bots of the attacking realm (groups of eight, the High King's group included). The raid starts only with all of them."),
                     ("relic_raid_defenders", "32", defenders, "Relic raid: level-50 bots of the relic's realm called to defend when the raid is seen."),
                     ("relic_raid_third_realm", "0", thirdRealm, "Relic raid: level-50 bots of the third realm that join the fight. 0 keeps the third realm out."),
                     ("raid_muster_missing_groups", "2", musterMissingGroups, "Opening muster: how many assigned groups may be missing when the raid marches (0 to 10); the missing groups leave the raid. 0 keeps the old rule that every group must be there."),
                     ("dragon_raid_attackers", "80", dragonAttackers, "Dragon raid: level-50 bots of the realm that hunt its dragon (groups of eight, the High King's group included)."),
                 })
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO ServerProperty (Category, `Key`, Description, DefaultValue, Value, LastTimeRowUpdated, ServerProperty_ID)
                VALUES ('autonomous_rvr', @key, @description, @default, @value, @updated, @id)
                ON CONFLICT(`Key`) DO UPDATE SET
                    Value=excluded.Value,
                    LastTimeRowUpdated=excluded.LastTimeRowUpdated
                """;
            command.Parameters.AddWithValue("@key", key);
            command.Parameters.AddWithValue("@description", description);
            command.Parameters.AddWithValue("@default", defaultValue);
            command.Parameters.AddWithValue("@value", value.ToString(CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("O"));
            command.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    /// <summary>Owner 2026-12-12: the share of a march leader's speed song removed while it leads (0 to 100).</summary>
    public void PersistRaidMarchLeaderSpeedSongReduction(int percent)
    {
        if (percent is < RaidMarchLeaderSpeedSongReductionMinimum or > RaidMarchLeaderSpeedSongReductionMaximum)
            throw new InvalidOperationException("The march leader speed song reduction must be 0 to 100.");

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ServerProperty (Category, `Key`, Description, DefaultValue, Value, LastTimeRowUpdated, ServerProperty_ID)
            VALUES ('autonomous_rvr', 'raid_march_leader_speed_song_reduction', @description, '15', @value, @updated, @id)
            ON CONFLICT(`Key`) DO UPDATE SET
                Value=excluded.Value,
                LastTimeRowUpdated=excluded.LastTimeRowUpdated
            """;
        command.Parameters.AddWithValue("@description",
            "Raid march: percentage removed from the speed song a march leader receives from a Minstrel, Bard or Skald (0 to 100; the leader never falls below base speed).");
        command.Parameters.AddWithValue("@value", percent.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
        command.ExecuteNonQuery();
    }

    /// <summary>Owner 2026-12-13: the maximum damage a dragon deals per hit, after mitigation (0 disables the cap).</summary>
    public void PersistDragonAttackDamageCap(int cap)
    {
        if (cap is < DragonAttackDamageCapMinimum or > DragonAttackDamageCapMaximum)
            throw new InvalidOperationException("The dragon damage cap must be 0 to 10000 (0 disables the cap).");

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ServerProperty (Category, `Key`, Description, DefaultValue, Value, LastTimeRowUpdated, ServerProperty_ID)
            VALUES ('autonomous_rvr', 'dragon_attack_damage_cap', @description, '900', @value, @updated, @id)
            ON CONFLICT(`Key`) DO UPDATE SET
                Value=excluded.Value,
                LastTimeRowUpdated=excluded.LastTimeRowUpdated
            """;
        command.Parameters.AddWithValue("@description",
            "Dragon raid: maximum damage a dragon deals per hit, after the target's resistances and absorption, criticals included. 0: no cap.");
        command.Parameters.AddWithValue("@value", cap.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
        command.ExecuteNonQuery();
    }

    public void PersistGm(bool enabled)
    {
        string account = PortableCredentials.ReadOrCreate(_install.Runtime).Account;
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "CREATE TABLE IF NOT EXISTS offline_local_options (Key TEXT PRIMARY KEY,Value TEXT NOT NULL)";
        command.ExecuteNonQuery();
        command.CommandText = "INSERT INTO offline_local_options VALUES ('MakeMeGM',@value) ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value";
        command.Parameters.AddWithValue("@value", enabled ? "true" : "false");
        command.ExecuteNonQuery();
        command.CommandText = "UPDATE Account SET PrivLevel=@privilege WHERE Name=@account";
        command.Parameters.AddWithValue("@privilege", enabled ? 2 : 1);
        command.Parameters.AddWithValue("@account", account);
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("Your local account must exist before changing GM access. Enter the game once, then stop the server and retry.");
        transaction.Commit();
    }
}
