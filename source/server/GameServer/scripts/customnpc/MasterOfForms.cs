using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-19: shows the bodies of the client's monsters.csv (the people models: merchants, guards, races) one at a time,
    /// beside the NPC and with nothing worn, and says which model id to write in a mob or an NPC template to use one.
    /// </summary>
    public class MasterOfForms : ModelShowcaseMaster
    {
        protected override string Greeting =>
            "I keep the bodies a mob or an NPC can be given, free of charge.\n" +
            "Choose a race and I will show you its bodies, one at a time, standing beside me with nothing worn. " +
            "Each one stays for two minutes.";

        protected override string Noun => "bodies";

        protected override IReadOnlyList<ModelShowcaseCatalog.Entry> LoadEntries()
        {
            var usedBy = new Dictionary<int, int>();
            foreach (DbMob mob in GameServer.Database.SelectAllObjects<DbMob>())
                if (mob.Model > 0)
                    usedBy[mob.Model] = usedBy.GetValueOrDefault(mob.Model) + 1;

            // A template's Model may hold several ids ("12;34"): the NPC takes one of them at random.
            foreach (DbNpcTemplate template in GameServer.Database.SelectAllObjects<DbNpcTemplate>())
                foreach (string part in (template.Model ?? string.Empty).Split(';', ','))
                    if (int.TryParse(part.Trim(), out int model) && model > 0)
                        usedBy[model] = usedBy.GetValueOrDefault(model) + 1;

            return ModelShowcaseCatalog.BodyEntries(
                ModelShowcaseCatalog.ParseBodies(ModelShowcaseCatalog.ReadResource(ModelShowcaseCatalog.BodiesResource)), usedBy);
        }

        protected override void Show(GamePlayer player, ModelShowcaseCatalog.Entry entry)
        {
            var display = new DisplayModel(player, (ushort)entry.Model, "Model " + entry.Model);
            if (!display.PlaceBeside(this))
            {
                SendReply(player, "I cannot show it here.");
                return;
            }

            SendReply(player, $"Model {entry.Model}: {entry.Name} ({entry.Detail}).\n" +
                              $"Write {entry.Model} as the Model of a mob or of an NPC template to use it. " +
                              (entry.Used == 0 ? "No mob or template uses it yet." : $"{entry.Used} mobs and templates use it."));
        }
    }
}
