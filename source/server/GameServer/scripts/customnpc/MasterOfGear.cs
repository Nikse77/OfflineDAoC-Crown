using System.Collections.Generic;
using System.Linq;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-19: shows the weapon, shield and armor models of the client's objects.csv on a reflection of the player (as the
    /// reskin NPCs do), and says which model id to write in an item template to use one. The slot of a model some item already
    /// uses is the real one; for the others it is a guess from the client's catalog, and says so. What the item table uses is read
    /// once, when the menu is first opened after a server start.
    /// </summary>
    public class MasterOfGear : ModelShowcaseMaster
    {
        protected override string Greeting =>
            "I keep the looks a weapon, a shield or a piece of armor can be given, free of charge.\n" +
            "Choose a group and I will show you its models, one at a time, on a reflection of yourself. " +
            "Each one stays for two minutes.";

        protected override string Noun => "models";

        protected override IReadOnlyList<ModelShowcaseCatalog.Entry> LoadEntries()
        {
            var usage = new Dictionary<int, ModelShowcaseCatalog.GearUsage>();
            foreach (IGrouping<int, DbItemTemplate> group in GameServer.Database.SelectAllObjects<DbItemTemplate>().Where(template => template.Model > 0).GroupBy(template => template.Model))
                usage[group.Key] = new ModelShowcaseCatalog.GearUsage(group.Count(), MostCommon(group, template => template.Item_Type), MostCommon(group, template => template.Object_Type));

            return ModelShowcaseCatalog.GearEntries(
                ModelShowcaseCatalog.ParseGear(ModelShowcaseCatalog.ReadResource(ModelShowcaseCatalog.GearResource)), usage);
        }

        protected override void Show(GamePlayer player, ModelShowcaseCatalog.Entry entry)
        {
            bool shield = entry.Group == "shields";
            var template = new DbItemUnique
            {
                Name = entry.Name,
                Model = entry.Model,
                Item_Type = entry.Slot,
                Object_Type = shield ? ModelShowcaseCatalog.ShieldObjectType : 0,
                Hand = entry.Slot == (int)eInventorySlot.TwoHandWeapon ? 1 : 0,
            };
            DbInventoryItem item = GameInventoryItem.Create(template);

            var display = new DisplayModel(player, item);
            if (!display.PlaceBeside(this))
            {
                SendReply(player, "I cannot show it here.");
                return;
            }

            if (shield || entry.Slot is >= (int)eInventorySlot.RightHandWeapon and <= (int)eInventorySlot.DistanceWeapon)
                display.ShowDrawn(item);
            else
                player.Out.SendLivingEquipmentUpdate(display);

            SendReply(player, $"Model {entry.Model}: {entry.Name} ({entry.Detail}).\n" +
                              $"Write {entry.Model} as the Model of an item template to use it. " +
                              (entry.Used == 0 ? "No item uses it yet." : $"{entry.Used} items use it."));
        }

        private static int MostCommon(IEnumerable<DbItemTemplate> templates, System.Func<DbItemTemplate, int> value) =>
            templates.GroupBy(value).OrderByDescending(group => group.Count()).First().Key;
    }
}
