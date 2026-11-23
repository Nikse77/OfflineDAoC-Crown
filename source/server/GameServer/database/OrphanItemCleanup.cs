using System;
using DOL.Database;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-23: at every start, before the world, the players and the bots load, delete every ItemUnique row
/// that no Inventory row references. The owner keeps a full database backup from before the first cleanup; the game
/// code only reaches an ItemUnique through Inventory.UTemplate_Id, so the unreferenced rows are dead data.
/// </summary>
public static class OrphanItemCleanup
{
    private static readonly Logger Log = LoggerManager.Create(typeof(OrphanItemCleanup));
    private const int MinimumItemsForVacuum = 1000;

    public const string OrphanWhere =
        "NOT EXISTS (SELECT 1 FROM `Inventory` AS `inv` WHERE `inv`.`UTemplate_Id` = `ItemUnique`.`Id_nb`)";

    public static string DeleteSql =>
        $"DELETE FROM `ItemUnique` WHERE {OrphanWhere}";

    public static void Run()
    {
        try
        {
            IObjectDatabase database = GameServer.Database;
            database.RegisterDataObject(typeof(DbItemUnique));

            int before = database.GetObjectCount<DbItemUnique>();
            int candidates = database.GetObjectCount<DbItemUnique>(OrphanWhere);
            if (candidates == 0)
            {
                Log.Info($"ORPHAN_ITEM_CLEANUP nothing to do; itemUnique={before}");
                return;
            }

#pragma warning disable CS0618 // raw SQL: there is no bulk delete/vacuum API in the object database
            if (!database.ExecuteNonQuery(DeleteSql))
            {
                Log.Error($"ORPHAN_ITEM_CLEANUP could not delete {candidates} rows");
                return;
            }

            // A few new orphans do not justify rewriting the whole database at every start.
            if (candidates >= MinimumItemsForVacuum && !database.ExecuteNonQuery("VACUUM"))
                Log.Warn("ORPHAN_ITEM_CLEANUP deleted the rows but VACUUM failed; the file was not compacted");
#pragma warning restore CS0618

            int after = database.GetObjectCount<DbItemUnique>();
            Log.Info($"ORPHAN_ITEM_CLEANUP deleted={candidates} before={before} after={after}");
        }
        catch (Exception exception)
        {
            Log.Error($"ORPHAN_ITEM_CLEANUP failed: {exception}");
        }
    }
}
