using System.Data.SQLite;
using System.IO;
using OfflineDaoc.BotChat;
using OfflineDaoc.Launcher;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// Everything the launcher does to the bot roster: creating characters, deleting them (queued for a
/// running server, removed at once from a stopped one) and queueing a teleport of the player's own
/// character onto a bot.
/// </summary>
internal sealed class RosterAdmin
{
    private sealed record StartingLocation(int RegionId, int X, int Y, int Z, int ZoneId = 0, string ZoneName = "");

    private readonly Install _install;
    private readonly ServerControl _server;

    public RosterAdmin(Install install, ServerControl server)
    {
        _install = install;
        _server = server;
    }

    private bool ServerRunning() => _server.IsRunningOrPresent();

    /* ---------------- create ---------------- */

    public IReadOnlyList<BotCharacterGenerator.Identity> Generate(int realm, int count, int level)
    {
        if (count is not (8 or 80))
            throw new ArgumentOutOfRangeException(nameof(count));
        if (level is not (1 or 50)) throw new ArgumentOutOfRangeException(nameof(level));
        return GenerateBalancedBatch(realm, count, level);
    }

    /// <summary>Creates 1–80 balanced characters at the requested level; the server loads them without a restart.</summary>
    public IReadOnlyList<BotCharacterGenerator.Identity> GenerateBalancedBatch(int realm, int count, int level = 1)
    {
        if (!File.Exists(_install.Database))
            throw new InvalidOperationException("The prepared world database is missing.");
        if (count is < 1 or > 80)
            throw new ArgumentOutOfRangeException(nameof(count), "The number of bots must be between 1 and 80.");
        if (level is < 1 or > 50) throw new ArgumentOutOfRangeException(nameof(level), "The level must be between 1 and 50.");

        using var connection = Sql.OpenWritable(_install.Database);
        using (var busy = connection.CreateCommand())
        {
            busy.CommandText = "PRAGMA busy_timeout=10000; PRAGMA foreign_keys=OFF;";
            busy.ExecuteNonQuery();
        }

        using var transaction = connection.BeginTransaction();
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var names = connection.CreateCommand())
        {
            names.Transaction = transaction;
            names.CommandText = "SELECT Name FROM offline_world_bots UNION SELECT Name FROM DOLCharacters";
            using var reader = names.ExecuteReader();
            while (reader.Read()) reserved.Add(reader.GetString(0));
        }

        bool allowSluaghbinder = SluaghbinderEnabled(connection, transaction);
        // The realm's roster by class: each new bot takes the class the proportions of a perfect party of eight lack most.
        var classCounts = new Dictionary<int, int>();
        using (var roster = connection.CreateCommand())
        {
            roster.Transaction = transaction;
            roster.CommandText = "SELECT ClassId, COUNT(*) FROM offline_world_bots WHERE Realm=@realm AND IsRetired=0 GROUP BY ClassId";
            roster.Parameters.AddWithValue("@realm", realm);
            using var counts = roster.ExecuteReader();
            while (counts.Read()) classCounts[counts.GetInt32(0)] = counts.GetInt32(1);
        }

        var identities = new List<BotCharacterGenerator.Identity>(count);
        void Add(BotCharacterGenerator.Identity identity) =>
            InsertIdentity(connection, transaction, identity, level, identities);

        for (int index = 0; index < count; index++)
            Add(BotCharacterGenerator.GenerateBalanced(realm, reserved, allowSluaghbinder, classCounts));

        // Owner 2026-11-22: the stealth classes are 3% of the realm's normal bots, created in addition to the requested batch;
        // 100 requested bots on an empty realm make 100 normal bots and 3 stealth. The stealth already in the realm count:
        // pressing +8 ten times does not multiply the quota.
        int normalBots = classCounts.Where(pair => !BotCharacterGenerator.IsStealthClass(pair.Key)).Sum(pair => pair.Value);
        int stealthBots = classCounts.Where(pair => BotCharacterGenerator.IsStealthClass(pair.Key)).Sum(pair => pair.Value);
        int stealthToAdd = BotCharacterGenerator.StealthToAdd(normalBots, stealthBots);
        for (int index = 0; index < stealthToAdd; index++)
            Add(BotCharacterGenerator.GenerateStealth(realm, reserved, allowSluaghbinder, classCounts));

        UpdatePopulationTarget(connection, transaction);
        transaction.Commit();
        return identities;
    }

    /// <summary>
    /// Owner 2026-11-26: create the exact number of bots of one class and level chosen in the dashboard. The class fixes the realm;
    /// no stealth quota is added on top, because the owner picked the class deliberately.
    /// </summary>
    public IReadOnlyList<BotCharacterGenerator.Identity> GenerateSpecific(int realm, int classId, int level, int count)
    {
        if (!File.Exists(_install.Database))
            throw new InvalidOperationException("The prepared world database is missing.");
        if (level is < 1 or > 50)
            throw new ArgumentOutOfRangeException(nameof(level), "The level must be between 1 and 50.");
        if (count is < 1 or > 80)
            throw new ArgumentOutOfRangeException(nameof(count), "The number of bots must be between 1 and 80.");
        if (BotCharacterGenerator.ClassNameOf(realm, classId) == null)
            throw new ArgumentOutOfRangeException(nameof(classId), "The selected class is not offered in that realm.");

        using var connection = Sql.OpenWritable(_install.Database);
        using (var busy = connection.CreateCommand())
        {
            busy.CommandText = "PRAGMA busy_timeout=10000; PRAGMA foreign_keys=OFF;";
            busy.ExecuteNonQuery();
        }

        using var transaction = connection.BeginTransaction();
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var names = connection.CreateCommand())
        {
            names.Transaction = transaction;
            names.CommandText = "SELECT Name FROM offline_world_bots UNION SELECT Name FROM DOLCharacters";
            using var reader = names.ExecuteReader();
            while (reader.Read()) reserved.Add(reader.GetString(0));
        }

        bool allowSluaghbinder = SluaghbinderEnabled(connection, transaction);
        var identities = new List<BotCharacterGenerator.Identity>(count);
        for (int index = 0; index < count; index++)
        {
            BotCharacterGenerator.Identity identity =
                BotCharacterGenerator.GenerateClass(realm, classId, reserved, allowSluaghbinder);
            InsertIdentity(connection, transaction, identity, level, identities);
        }

        UpdatePopulationTarget(connection, transaction);
        transaction.Commit();
        return identities;
    }

    /// <summary>Changes the chat style for one or more bots, including parked ones.</summary>
    public int SetChatStyles(IReadOnlyCollection<long> botIds, string style, bool notifyServer)
    {
        if (!BotChatStyle.IsValid(style))
            throw new ArgumentOutOfRangeException(nameof(style), "Unknown bot chat style.");
        string normalized = BotChatStyle.Normalize(style);
        long[] ids = (botIds ?? Array.Empty<long>()).Distinct().Where(id => id > 0).ToArray();
        if (ids.Length == 0) return 0;

        using var connection = Sql.OpenWritable(_install.Database);
        using (var busy = connection.CreateCommand())
        {
            busy.CommandText = "PRAGMA busy_timeout=10000;";
            busy.ExecuteNonQuery();
        }
        bool canQueue = notifyServer && Sql.TableExists(connection, "offline_bot_commands");
        using var transaction = connection.BeginTransaction();
        string now = DateTime.UtcNow.ToString("O");
        int changed = 0;
        foreach (long id in ids)
        {
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE offline_world_bots SET chat_style=@style WHERE BotId=@id";
            update.Parameters.AddWithValue("@style", normalized);
            update.Parameters.AddWithValue("@id", id);
            if (update.ExecuteNonQuery() == 0) continue;
            changed++;

            if (!canQueue) continue;
            using var queue = connection.CreateCommand();
            queue.Transaction = transaction;
            queue.CommandText = """
                INSERT INTO offline_bot_commands (BotId, CommandType, RequestedUtc, State)
                VALUES (@id, @command, @now, 'Pending')
                """;
            queue.Parameters.AddWithValue("@id", id);
            queue.Parameters.AddWithValue("@command", BotChatStyle.CommandPrefix + normalized);
            queue.Parameters.AddWithValue("@now", now);
            queue.ExecuteNonQuery();
        }
        transaction.Commit();
        return changed;
    }

    private static void InsertIdentity(SQLiteConnection connection, SQLiteTransaction transaction,
        BotCharacterGenerator.Identity identity, int level, ICollection<BotCharacterGenerator.Identity> identities)
    {
        StartingLocation start = level == 50
            ? CapitalStartingLocation(identity.Realm)
            : ChooseStartingLocation(connection, transaction, identity.Realm, identity.RaceId, identity.ClassId);
        string now = DateTime.UtcNow.ToString("O");
        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = """
            INSERT INTO offline_world_bots
                (Name, Realm, ClassId, ClassName, RaceId, RaceName, Gender, Level, Experience, RealmPoints,
                 ZoneName, Activity, IsOnline, IsAlive, LastUpdateUtc, MoneyCopper, InventoryRevision,
                 ZoneId, X, Y, Z, RegionId, Health, Mana, Endurance, BindRegionId, BindX, BindY, BindZ,
                 CurrentGoal, ObjectiveProgress, LastMeaningfulProgressUtc, IsRetired, chat_style)
            VALUES
                (@name, @realm, @classId, @className, @raceId, @raceName, @gender, @level, @xp, 0,
                 @zoneName, 'Queued at randomized starting location', 0, 1, @now, @money, 0,
                 @zoneId, @x, @y, @z, @region, 1, 0, 0, @region, @x, @y, @z,
                 'Awaiting staggered login queue', @placement, @now, 0, @chatStyle)
            """;
        insert.Parameters.AddWithValue("@name", identity.Name);
        insert.Parameters.AddWithValue("@level", level);
        insert.Parameters.AddWithValue("@xp", BotCharacterGenerator.ExperienceForLevel(level));
        insert.Parameters.AddWithValue("@money", level == 50 ? 100000000L : 0L);
        insert.Parameters.AddWithValue("@realm", identity.Realm);
        insert.Parameters.AddWithValue("@classId", identity.ClassId);
        insert.Parameters.AddWithValue("@className", identity.ClassName);
        insert.Parameters.AddWithValue("@raceId", identity.RaceId);
        insert.Parameters.AddWithValue("@raceName", identity.RaceName);
        insert.Parameters.AddWithValue("@gender", identity.Gender);
        insert.Parameters.AddWithValue("@now", now);
        insert.Parameters.AddWithValue("@region", start.RegionId);
        insert.Parameters.AddWithValue("@x", start.X);
        insert.Parameters.AddWithValue("@y", start.Y);
        insert.Parameters.AddWithValue("@z", start.Z);
        insert.Parameters.AddWithValue("@zoneId", start.ZoneId);
        insert.Parameters.AddWithValue("@zoneName", level == 50 ? start.ZoneName : start.RegionId is 51 or 151 or 181
            ? "Shrouded Isles starting area"
            : "Classic starting area");
        insert.Parameters.AddWithValue("@placement",
            $"Launcher assigned a realm/race/class-valid random start in region {start.RegionId} before server startup");
        insert.Parameters.AddWithValue("@chatStyle", BotChatStyle.FromName(identity.Name));
        insert.ExecuteNonQuery();
        if (level == 50)
        {
            long botId = connection.LastInsertRowId;
            using var gear = connection.CreateCommand();
            gear.Transaction = transaction;
            gear.CommandText = """
                INSERT INTO Inventory (Inventory_ID,OwnerID,ITemplate_Id,SlotPosition,Count,Condition,Durability,LastTimeRowUpdated)
                SELECT lower(hex(randomblob(16))),@owner,l.TemplateId,l.SlotPosition,1,t.MaxCondition,t.MaxDurability,@now
                FROM offline_level50_loadouts l JOIN ItemTemplate t ON t.Id_nb=l.TemplateId WHERE l.ClassId=@class
                """;
            gear.Parameters.AddWithValue("@owner", $"offlinebot:{botId}");
            gear.Parameters.AddWithValue("@now", now);
            gear.Parameters.AddWithValue("@class", identity.ClassId);
            if (gear.ExecuteNonQuery() < 15) throw new InvalidOperationException("The level-50 class template is missing or incomplete. No bots were added.");
        }
        identities.Add(identity);
    }

    // Mirrors the server's classes/enable_sluaghbinder property; a missing row means enabled (the "b" edition default).
    private static bool SluaghbinderEnabled(SQLiteConnection connection, SQLiteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT Value FROM ServerProperty WHERE `Key`='enable_sluaghbinder' LIMIT 1";
        object? value = command.ExecuteScalar();
        return value is not string text || !text.Trim().Equals("false", StringComparison.OrdinalIgnoreCase);
    }

    // Match the server's established capital recovery anchors. Its normal
    // login validation grounds these positions on the current navmesh.
    private static StartingLocation CapitalStartingLocation(int realm) => realm switch
    {
        1 => new(10, 35990, 30298, 8000, 26, "City of Camelot"),
        2 => new(101, 32020, 28294, 8819, 120, "Jordheim"),
        3 => new(201, 33197, 31200, 8000, 209, "Tir na Nog"),
        _ => throw new ArgumentOutOfRangeException(nameof(realm)),
    };

    private static StartingLocation ChooseStartingLocation(SQLiteConnection connection, SQLiteTransaction transaction,
        int realm, int raceId, int classId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT Region, XPos, YPos, ZPos
            FROM StartupLocation
            WHERE MinVersion <= 168
              AND (RealmID=0 OR RealmID=@realm)
              AND (RaceID=0 OR RaceID=@race)
              AND (ClassID=0 OR ClassID=@class)
              AND (XPos<>0 OR YPos<>0 OR ZPos<>0)
              AND ((@realm=1 AND Region IN (1,51))
                OR (@realm=2 AND Region IN (100,151))
                OR (@realm=3 AND Region IN (200,181)))
            GROUP BY Region, XPos, YPos, ZPos
            """;
        command.Parameters.AddWithValue("@realm", realm);
        command.Parameters.AddWithValue("@race", raceId);
        command.Parameters.AddWithValue("@class", classId);

        var starts = new List<StartingLocation>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            starts.Add(new StartingLocation(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3)));

        if (starts.Count == 0)
        {
            throw new InvalidOperationException(
                $"No authoritative Classic/Shrouded Isles starting location exists for realm {realm}, race {raceId}, class {classId}. No capital fallback was used.");
        }

        return starts[Random.Shared.Next(starts.Count)];
    }

    /* ---------------- delete ---------------- */

    /// <summary>Returns true when the deletion was queued for the running server.</summary>
    public bool DeleteBot(long botId)
    {
        using var connection = Sql.OpenWritable(_install.Database);
        using var transaction = connection.BeginTransaction();
        bool serverRunning = ServerRunning();
        if (serverRunning)
        {
            using var retire = connection.CreateCommand();
            retire.Transaction = transaction;
            retire.CommandText = "UPDATE offline_world_bots SET IsRetired=1, Activity='Deletion requested', CurrentGoal='', LastUpdateUtc=@now WHERE BotId=@id";
            retire.Parameters.AddWithValue("@id", botId);
            retire.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));
            if (retire.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("The selected character no longer exists.");

            using var queue = connection.CreateCommand();
            queue.Transaction = transaction;
            queue.CommandText = "INSERT INTO offline_bot_commands (BotId, CommandType, RequestedUtc, State) VALUES (@id, 'Delete', @now, 'Pending')";
            queue.Parameters.AddWithValue("@id", botId);
            queue.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));
            queue.ExecuteNonQuery();
        }
        else
        {
            PurgeBotData(connection, transaction, botId);
        }

        UpdatePopulationTarget(connection, transaction);
        transaction.Commit();
        return serverRunning;
    }

    /// <summary>Returns true when the deletion was queued for the running server.</summary>
    public bool DeleteAllBots()
    {
        using var connection = Sql.OpenWritable(_install.Database);
        using var transaction = connection.BeginTransaction();
        bool serverRunning = ServerRunning();
        string now = DateTime.UtcNow.ToString("O");
        if (serverRunning)
        {
            using (var queue = connection.CreateCommand())
            {
                queue.Transaction = transaction;
                queue.CommandText = """
                    INSERT INTO offline_bot_commands (BotId, CommandType, RequestedUtc, State)
                    SELECT b.BotId, 'Delete', @now, 'Pending'
                    FROM offline_world_bots b
                    WHERE b.IsRetired=0
                      AND NOT EXISTS (
                          SELECT 1 FROM offline_bot_commands c
                          WHERE c.BotId=b.BotId AND c.CommandType='Delete' AND c.State IN ('Pending','Processing'))
                    """;
                queue.Parameters.AddWithValue("@now", now);
                queue.ExecuteNonQuery();
            }

            using var retire = connection.CreateCommand();
            retire.Transaction = transaction;
            retire.CommandText = "UPDATE offline_world_bots SET IsRetired=1, Activity='Deletion requested', CurrentGoal='', LastUpdateUtc=@now WHERE IsRetired=0";
            retire.Parameters.AddWithValue("@now", now);
            retire.ExecuteNonQuery();
        }
        else
        {
            foreach (string sql in new[]
            {
                "DELETE FROM Inventory WHERE OwnerID LIKE 'offlinebot:%'",
                "DELETE FROM offline_auction_escrow WHERE BidderBotId IN (SELECT BotId FROM offline_world_bots)",
                "DELETE FROM offline_auction_ledger WHERE SellerBotId IN (SELECT BotId FROM offline_world_bots) OR BuyerBotId IN (SELECT BotId FROM offline_world_bots)",
                "DELETE FROM offline_auction_listings WHERE SellerBotId IN (SELECT BotId FROM offline_world_bots) OR HighBidderBotId IN (SELECT BotId FROM offline_world_bots)",
                "DELETE FROM offline_bot_commands WHERE BotId IN (SELECT BotId FROM offline_world_bots)",
                "DELETE FROM offline_world_bots",
            })
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }

            // Every bot is gone: the guilds the bots founded go with them, and so do all bot memberships (a bot that was
            // invited into a player's guild leaves it). Player guilds and their players are left alone.
            RemoveAutomaticGuilds(connection, transaction, AllAutomaticGuilds);
            if (TableExists(connection, transaction, "offline_world_bot_guild"))
                Execute(connection, transaction, "DELETE FROM offline_world_bot_guild");
        }

        UpdatePopulationTarget(connection, transaction);
        transaction.Commit();
        return serverRunning;
    }

    /// <summary>How many live bots match the level and/or class filters.</summary>
    public int CountMatchingBots(int? level, int? classId)
    {
        if (level == null && classId == null)
            throw new InvalidOperationException("Choose a level or a class.");

        using var connection = Sql.OpenReadOnly(_install.Database);
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM offline_world_bots b
            WHERE b.IsRetired=0
              AND (@level IS NULL OR b.Level=@level)
              AND (@class IS NULL OR b.ClassId=@class)
            """;
        command.Parameters.AddWithValue("@level", level.HasValue ? (object)level.Value : DBNull.Value);
        command.Parameters.AddWithValue("@class", classId.HasValue ? (object)classId.Value : DBNull.Value);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    /// <summary>
    /// Owner 2026-11-26: delete every bot that matches the level and/or class filters, with the same queue/immediate rule as
    /// <see cref="DeleteAllBots"/>. Returns how many bots matched and whether the deletion was queued for a running server.
    /// </summary>
    public (int Count, bool Queued) DeleteMatchingBots(int? level, int? classId)
    {
        if (level == null && classId == null)
            throw new InvalidOperationException("Choose a level or a class.");

        using var connection = Sql.OpenWritable(_install.Database);
        using var transaction = connection.BeginTransaction();
        bool serverRunning = ServerRunning();
        string now = DateTime.UtcNow.ToString("O");
        var ids = new List<long>();
        using (var select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText = """
                SELECT b.BotId FROM offline_world_bots b
                WHERE b.IsRetired=0
                  AND (@level IS NULL OR b.Level=@level)
                  AND (@class IS NULL OR b.ClassId=@class)
                  AND NOT EXISTS (
                      SELECT 1 FROM offline_bot_commands c
                      WHERE c.BotId=b.BotId AND c.CommandType='Delete' AND c.State IN ('Pending','Processing'))
                """;
            select.Parameters.AddWithValue("@level", level.HasValue ? (object)level.Value : DBNull.Value);
            select.Parameters.AddWithValue("@class", classId.HasValue ? (object)classId.Value : DBNull.Value);
            using var reader = select.ExecuteReader();
            while (reader.Read()) ids.Add(reader.GetInt64(0));
        }

        if (ids.Count == 0)
        {
            transaction.Commit();
            return (0, serverRunning);
        }

        if (serverRunning)
        {
            using var queue = connection.CreateCommand();
            queue.Transaction = transaction;
            queue.CommandText = "INSERT INTO offline_bot_commands (BotId, CommandType, RequestedUtc, State) VALUES (@id, 'Delete', @now, 'Pending')";
            var queueId = queue.Parameters.AddWithValue("@id", 0L);
            queue.Parameters.AddWithValue("@now", now);
            using var retire = connection.CreateCommand();
            retire.Transaction = transaction;
            retire.CommandText = "UPDATE offline_world_bots SET IsRetired=1, Activity='Deletion requested', CurrentGoal='', LastUpdateUtc=@now WHERE BotId=@id";
            var retireId = retire.Parameters.AddWithValue("@id", 0L);
            retire.Parameters.AddWithValue("@now", now);
            foreach (long id in ids)
            {
                queueId.Value = id;
                queue.ExecuteNonQuery();
                retireId.Value = id;
                retire.ExecuteNonQuery();
            }
        }
        else
        {
            foreach (long id in ids)
                PurgeBotData(connection, transaction, id);
        }

        UpdatePopulationTarget(connection, transaction);
        transaction.Commit();
        return (ids.Count, serverRunning);
    }

    private static void PurgeBotData(SQLiteConnection connection, SQLiteTransaction transaction, long botId)
    {
        string owner = $"offlinebot:{botId}";
        foreach (string sql in new[]
        {
            "DELETE FROM Inventory WHERE OwnerID=@owner",
            "DELETE FROM offline_auction_escrow WHERE BidderBotId=@id",
            "DELETE FROM offline_auction_ledger WHERE SellerBotId=@id OR BuyerBotId=@id",
            "DELETE FROM offline_auction_listings WHERE SellerBotId=@id OR HighBidderBotId=@id",
            "DELETE FROM offline_bot_commands WHERE BotId=@id",
            "DELETE FROM offline_world_bots WHERE BotId=@id",
        })
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            command.Parameters.AddWithValue("@id", botId);
            command.Parameters.AddWithValue("@owner", owner);
            command.ExecuteNonQuery();
        }

        // The bot leaves its guild; a guild the bots founded that is left without members goes too.
        if (TableExists(connection, transaction, "offline_world_bot_guild"))
        {
            using var membership = connection.CreateCommand();
            membership.Transaction = transaction;
            membership.CommandText = "DELETE FROM offline_world_bot_guild WHERE BotId=@id";
            membership.Parameters.AddWithValue("@id", botId);
            membership.ExecuteNonQuery();
            RemoveAutomaticGuilds(connection, transaction, EmptyAutomaticGuilds);
        }
    }

    private const string AllAutomaticGuilds = "SELECT GuildID FROM offline_world_auto_guild";

    private const string EmptyAutomaticGuilds =
        AllAutomaticGuilds + " WHERE GuildID NOT IN (SELECT GuildID FROM offline_world_bot_guild)";

    /// <summary>
    /// Deletes guilds the gamebots founded (those in offline_world_auto_guild) with a stopped server, as the running server does
    /// when it disbands one: their keeps go back unclaimed at the starting keep level (AbstractGameKeep.Release), their ranks and
    /// the guild row are removed, and so is the mark. <paramref name="guildIds"/> is a constant sub-select of guild ids.
    /// </summary>
    private static void RemoveAutomaticGuilds(SQLiteConnection connection, SQLiteTransaction transaction, string guildIds)
    {
        if (!TableExists(connection, transaction, "offline_world_auto_guild")
            || !TableExists(connection, transaction, "offline_world_bot_guild"))
            return;

        foreach (string sql in new[]
        {
            $"""
             UPDATE Keep
             SET ClaimedGuildName='',
                 Level=COALESCE((SELECT CAST(Value AS INTEGER) FROM ServerProperty WHERE Key='starting_keep_level'), 4)
             WHERE ClaimedGuildName IN (SELECT GuildName FROM Guild WHERE GuildID IN ({guildIds}))
             """,
            $"UPDATE DOLCharacters SET GuildID='' WHERE GuildID IN ({guildIds})",
            $"DELETE FROM GuildRank WHERE GuildID IN ({guildIds})",
            $"DELETE FROM Guild WHERE GuildID IN ({guildIds})",
            $"DELETE FROM offline_world_auto_guild WHERE GuildID IN ({guildIds})",
        })
            Execute(connection, transaction, sql);
    }

    private static bool TableExists(SQLiteConnection connection, SQLiteTransaction transaction, string table)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name";
        command.Parameters.AddWithValue("@name", table);
        return Convert.ToInt32(command.ExecuteScalar()) > 0;
    }

    private static void Execute(SQLiteConnection connection, SQLiteTransaction transaction, string sql)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void UpdatePopulationTarget(SQLiteConnection connection, SQLiteTransaction transaction)
    {
        int count;
        using (var countCommand = connection.CreateCommand())
        {
            countCommand.Transaction = transaction;
            countCommand.CommandText = "SELECT COUNT(*) FROM offline_world_bots WHERE IsRetired=0";
            count = Convert.ToInt32(countCommand.ExecuteScalar());
        }

        int target = count;
        using (var settings = connection.CreateCommand())
        {
            settings.Transaction = transaction;
            settings.CommandText = "UPDATE offline_population_settings SET Value=CASE Key WHEN 'PopulationEnabled' THEN @enabled WHEN 'ActiveTarget' THEN @target WHEN 'HardActiveCap' THEN '0' ELSE Value END WHERE Key IN ('PopulationEnabled','ActiveTarget','HardActiveCap')";
            settings.Parameters.AddWithValue("@enabled", count > 0 ? "true" : "false");
            settings.Parameters.AddWithValue("@target", target.ToString());
            settings.ExecuteNonQuery();
        }

        using (var serverProperties = connection.CreateCommand())
        {
            serverProperties.Transaction = transaction;
            serverProperties.CommandText = "UPDATE ServerProperty SET Value=CASE Key WHEN 'population_enabled' THEN @enabled WHEN 'active_target' THEN @target WHEN 'hard_active_cap' THEN '0' ELSE Value END WHERE Key IN ('population_enabled','active_target','hard_active_cap')";
            serverProperties.Parameters.AddWithValue("@enabled", count > 0 ? "true" : "false");
            serverProperties.Parameters.AddWithValue("@target", target.ToString());
            serverProperties.ExecuteNonQuery();
        }
    }

    /* ---------------- teleport ---------------- */

    public void QueueTeleport(long botId, string account)
    {
        using var connection = Sql.OpenWritable(_install.Database, 5);
        InsertOrReplaceTeleportCommand(connection, botId, account, DateTime.UtcNow);
    }

    private static void InsertOrReplaceTeleportCommand(SQLiteConnection connection, long botId, string account, DateTime requestedUtc)
    {
        if (connection.State != System.Data.ConnectionState.Open)
            throw new InvalidOperationException("The local game database is not open.");
        if (string.IsNullOrWhiteSpace(account))
            throw new InvalidOperationException("The launcher account is not configured.");
        if (!Sql.TableExists(connection, "offline_world_bots") || !Sql.TableExists(connection, "offline_bot_commands") ||
            !Sql.ColumnExists(connection, "offline_bot_commands", "RequestedByAccount"))
            throw new InvalidOperationException("The updated server is still starting. Wait until Enter Realm is available, then try again.");

        using var transaction = connection.BeginTransaction();
        using (var target = connection.CreateCommand())
        {
            target.Transaction = transaction;
            target.CommandText = "SELECT COUNT(*) FROM offline_world_bots WHERE BotId=@id AND IsOnline=1 AND IsRetired=0";
            target.Parameters.AddWithValue("@id", botId);
            if (Convert.ToInt32(target.ExecuteScalar()) != 1)
                throw new InvalidOperationException("The selected playerbot is no longer online.");
        }

        string now = requestedUtc.ToString("O");
        int replaced;
        using (var replace = connection.CreateCommand())
        {
            replace.Transaction = transaction;
            replace.CommandText = """
                UPDATE offline_bot_commands
                SET BotId=@id, RequestedUtc=@now, State='Pending', CompletedUtc=NULL, Error=NULL
                WHERE CommandId = (
                    SELECT CommandId FROM offline_bot_commands
                    WHERE CommandType='TeleportToBot' AND RequestedByAccount=@account AND State<>'Processing'
                    ORDER BY CASE WHEN State='Pending' THEN 0 ELSE 1 END, CommandId DESC
                    LIMIT 1)
                """;
            replace.Parameters.AddWithValue("@id", botId);
            replace.Parameters.AddWithValue("@now", now);
            replace.Parameters.AddWithValue("@account", account.Trim());
            replaced = replace.ExecuteNonQuery();
        }

        if (replaced == 0)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO offline_bot_commands
                    (BotId, CommandType, RequestedUtc, State, RequestedByAccount)
                VALUES (@id, 'TeleportToBot', @now, 'Pending', @account)
                """;
            insert.Parameters.AddWithValue("@id", botId);
            insert.Parameters.AddWithValue("@now", now);
            insert.Parameters.AddWithValue("@account", account.Trim());
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
    }
}
