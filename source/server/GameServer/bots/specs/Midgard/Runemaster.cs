namespace DOL.GS
{
    public class RunemasterBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-16: the speed (up to 45) and the bolts and direct damage of the Runecarving base line are the Runemaster's at its
        /// character level. The builds are made on the quality of the attacks: Darkness 50 (the direct damage with debuff), or
        /// Runecarving 47 (the second bolt line and the resist debuffs), and a mixed one. The points left over go to the third line.
        /// </summary>
        public RunemasterBotSpec(eSpecType spec)
        {
            SpecName = "RunemasterBotSpec";

            WeaponOneType = eObjectType.Staff;
            Is2H = true;

            var randVariance = spec switch
            {
                eSpecType.DarkRune => Util.Random(0, 1),
                eSpecType.RuneRune => 2,
                _ => Util.Random(2),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.DarkRune;
                Add(Specs.Darkness, 50, 1.0f);
                Add(Specs.Runecarving, 20, 0.1f);
                Add(Specs.Suppression, 4, 0.0f);
                break;

                case 1:
                SpecType = eSpecType.DarkRune;
                Add(Specs.Darkness, 40, 1.0f);
                Add(Specs.Runecarving, 28, 0.1f);
                Add(Specs.Suppression, 22, 0.0f);
                break;

                case 2:
                SpecType = eSpecType.RuneRune;
                Add(Specs.Runecarving, 47, 1.0f);
                Add(Specs.Darkness, 24, 0.1f);
                Add(Specs.Suppression, 11, 0.0f);
                break;
            }
        }
    }
}
