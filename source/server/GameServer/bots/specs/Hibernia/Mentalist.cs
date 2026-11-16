namespace DOL.GS
{
    public class MentalistBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: two builds for each family, and only builds with Mentalism 28 or more (its mez and heals): the Mentalism
        /// builds kept are the one with 50 and the one with 42 and Light 33. The leftovers are all smaller than the cheapest next level.
        /// </summary>
        public MentalistBotSpec(eSpecType spec)
        {
            SpecName = "MentalistBotSpec";

            WeaponOneType = eObjectType.Staff;
            Is2H = true;

            var randVariance = spec switch
            {
                eSpecType.LightMenta => Util.Random(0, 1),
                eSpecType.ManaMenta => Util.Random(2, 3),
                eSpecType.MentaMenta => Util.Random(4, 5),
                _ => Util.Random(5),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.LightMenta;
                Add(Specs.Light, 45, 1.0f);
                Add(Specs.Mentalism, 28, 0.1f);
                Add(Specs.Mana, 10, 0.0f);
                break;

                case 1:
                SpecType = eSpecType.LightMenta;
                Add(Specs.Light, 42, 1.0f);
                Add(Specs.Mentalism, 33, 0.1f);
                Add(Specs.Mana, 7, 0.0f);
                break;

                case 2:
                SpecType = eSpecType.ManaMenta;
                Add(Specs.Mana, 46, 1.0f);
                Add(Specs.Mentalism, 28, 0.1f);
                Add(Specs.Light, 4, 0.0f);
                break;

                case 3:
                SpecType = eSpecType.ManaMenta;
                Add(Specs.Mana, 44, 1.0f);
                Add(Specs.Mentalism, 31, 0.1f);
                Add(Specs.Light, 4, 0.0f);
                break;

                case 4:
                SpecType = eSpecType.MentaMenta;
                Add(Specs.Mentalism, 50, 1.0f);
                Add(Specs.Mana, 4, 0.0f);
                Add(Specs.Light, 20, 0.1f);
                break;

                case 5:
                SpecType = eSpecType.MentaMenta;
                Add(Specs.Mentalism, 42, 1.0f);
                Add(Specs.Mana, 7, 0.0f);
                Add(Specs.Light, 33, 0.1f);
                break;
            }
        }
    }
}
