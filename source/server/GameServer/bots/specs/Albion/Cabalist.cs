namespace DOL.GS
{
    public class CabalistBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: two builds per family (Matter, Body, Spirit), each spending the whole budget (about 1,490 spec points at
        /// level 50). The Simulacrum pet and the base Lifedrain are free at the character level.
        /// </summary>
        public CabalistBotSpec(eSpecType spec)
        {
            SpecName = "CabalistBotSpec";

            WeaponOneType = eObjectType.Staff;
            Is2H = true;

            var randVariance = spec switch
            {
                eSpecType.MatterCab => Util.Random(0, 1),
                eSpecType.BodyCab => Util.Random(2, 3),
                eSpecType.SpiritCab => Util.Random(4, 5),
                _ => Util.Random(5),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.MatterCab;
                Add(Specs.Matter_Magic, 50, 1.0f);
                Add(Specs.Spirit_Magic, 20, 0.1f);
                Add(Specs.Body_Magic, 4, 0.0f);
                break;

                case 1:
                SpecType = eSpecType.MatterCab;
                Add(Specs.Matter_Magic, 46, 1.0f);
                Add(Specs.Spirit_Magic, 28, 0.1f);
                Add(Specs.Body_Magic, 4, 0.0f);
                break;

                case 2:
                SpecType = eSpecType.BodyCab;
                Add(Specs.Body_Magic, 50, 1.0f);
                Add(Specs.Spirit_Magic, 20, 0.1f);
                Add(Specs.Matter_Magic, 4, 0.0f);
                break;

                case 3:
                SpecType = eSpecType.BodyCab;
                Add(Specs.Body_Magic, 46, 1.0f);
                Add(Specs.Matter_Magic, 27, 0.2f);
                Add(Specs.Spirit_Magic, 8, 0.1f);
                break;

                case 4:
                SpecType = eSpecType.SpiritCab;
                Add(Specs.Spirit_Magic, 50, 1.0f);
                Add(Specs.Body_Magic, 20, 0.1f);
                Add(Specs.Matter_Magic, 4, 0.0f);
                break;

                case 5:
                SpecType = eSpecType.SpiritCab;
                Add(Specs.Spirit_Magic, 38, 0.9f);
                Add(Specs.Matter_Magic, 38, 0.1f);
                Add(Specs.Body_Magic, 4, 0.0f);
                break;
            }
        }
    }
}
