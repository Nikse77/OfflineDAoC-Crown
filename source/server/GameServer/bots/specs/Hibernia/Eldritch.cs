namespace DOL.GS
{
    public class EldritchBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: two builds for each family, the two with different second lines; the points a build could not use are
        /// spent on a small third line (the most the leftover buys), so the build keeps its levels in the other two.
        /// </summary>
        public EldritchBotSpec(eSpecType spec)
        {
            SpecName = "EldritchBotSpec";

            WeaponOneType = eObjectType.Staff;
            Is2H = true;

            var randVariance = spec switch
            {
                eSpecType.LightEld => Util.Random(0, 1),
                eSpecType.ManaEld => Util.Random(2, 3),
                eSpecType.VoidEld => Util.Random(4, 5),
                _ => Util.Random(5),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.LightEld;
                Add(Specs.Light, 47, 1.0f);
                Add(Specs.Void, 26, 0.1f);
                Add(Specs.Mana, 5, 0.0f);
                break;

                case 1:
                SpecType = eSpecType.LightEld;
                Add(Specs.Light, 45, 1.0f);
                Add(Specs.Mana, 29, 0.1f);
                Add(Specs.Void, 6, 0.0f);
                break;

                case 2:
                SpecType = eSpecType.ManaEld;
                Add(Specs.Mana, 50, 1.0f);
                Add(Specs.Light, 20, 0.1f);
                Add(Specs.Void, 4, 0.0f);
                break;

                case 3:
                SpecType = eSpecType.ManaEld;
                Add(Specs.Mana, 50, 1.0f);
                Add(Specs.Void, 20, 0.1f);
                Add(Specs.Light, 4, 0.0f);
                break;

                case 4:
                SpecType = eSpecType.VoidEld;
                Add(Specs.Void, 46, 1.0f);
                Add(Specs.Light, 28, 0.1f);
                Add(Specs.Mana, 4, 0.0f);
                break;

                case 5:
                SpecType = eSpecType.VoidEld;
                Add(Specs.Void, 46, 1.0f);
                Add(Specs.Mana, 28, 0.1f);
                Add(Specs.Light, 4, 0.0f);
                break;
            }
        }
    }
}
