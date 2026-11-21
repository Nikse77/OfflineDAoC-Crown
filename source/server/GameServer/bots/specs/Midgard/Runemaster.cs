namespace DOL.GS
{
    public class RunemasterBotSpec : BotSpec
    {
        /// <summary>
        /// Owner 2026-11-21: two builds. The first takes Runecarving to 47 (the second bolt line and the resist debuffs) and puts everything
        /// else in Suppression; the second takes Darkness to 50 (the direct damage with debuff) and puts everything else in Suppression. The
        /// speed (up to 45) and the bolts and direct damage of the Runecarving base line are the Runemaster's at its character level. The
        /// line with the ratio 1.0 is raised first and the lines with the ratio 0.0 get what is left over at level 50, in turn, up to their
        /// caps (GameBot.SpendSpecPoints). A Runemaster has 1,494 points at level 50, made at once or levelled (GameBot.SpecPointsForLevel), and
        /// a level costs its number in points. Suppression takes what is left after the main line, which would strand up to 26 points; the
        /// third line takes the remainder, with a cap that the simulation of SpendSpecPoints chose to leave the fewest points unspent:
        /// Runecarving 47, Suppression 26, Darkness 5 leaves 3; Darkness 50, Suppression 20, Runecarving 4 leaves 2.
        /// </summary>
        public RunemasterBotSpec(eSpecType spec)
        {
            SpecName = "RunemasterBotSpec";

            WeaponOneType = eObjectType.Staff;
            Is2H = true;

            var randVariance = spec switch
            {
                eSpecType.DarkRune => 0,
                eSpecType.RuneRune => 1,
                _ => Util.Random(0, 1),
            };

            switch (randVariance)
            {
                case 0:
                SpecType = eSpecType.DarkRune;
                Add(Specs.Darkness, 50, 1.0f);
                Add(Specs.Suppression, 50, 0.0f);
                Add(Specs.Runecarving, 4, 0.0f);
                break;

                case 1:
                SpecType = eSpecType.RuneRune;
                Add(Specs.Runecarving, 47, 1.0f);
                Add(Specs.Suppression, 50, 0.0f);
                Add(Specs.Darkness, 5, 0.0f);
                break;
            }
        }
    }
}
