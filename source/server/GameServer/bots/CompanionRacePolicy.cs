using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-06: which race (and sex) the Albion companions of /spawn may have. Cleric and Friar: Briton females only;
    /// Paladin: Briton only; Armsman and Mercenary: Briton or Highlander; an Avalonian only as a mage. Companions only: the
    /// autonomous gamebots keep their own identity generator. Owner 2026-11-09: no Midgard companion is a Troll; Hibernia has no rule.
    /// Owner 2026-11-17: the Minstrel is a Briton female, the Sorcerer an Inconnu male, and every companion, of any class, has a
    /// small stature, Size 45 to 50.
    /// </summary>
    public static class CompanionRacePolicy
    {
        private static readonly HashSet<eCharacterClass> AlbionMages =
        [
            eCharacterClass.Cabalist, eCharacterClass.Necromancer, eCharacterClass.Sorcerer,
            eCharacterClass.Theurgist, eCharacterClass.Wizard,
        ];

        /// <summary>Owner 2026-11-17: every companion is small, Size 45 to 50 (the autonomous gamebots keep a random Size of 45 to 60).</summary>
        public const byte SmallSizeMin = 45, SmallSizeMax = 50, AnySizeMax = 60;

        /// <summary>The sex a class must have, or null when it is free.</summary>
        public static eGender? RequiredGender(eRealm realm, eCharacterClass characterClass) =>
            realm != eRealm.Albion ? null : characterClass switch
            {
                eCharacterClass.Cleric or eCharacterClass.Friar or eCharacterClass.Minstrel => eGender.Female,
                eCharacterClass.Sorcerer => eGender.Male,
                _ => null,
            };

        /// <summary>The races a companion of this class may have, out of the races the class can be. Never empty: a class the rules
        /// leave without any race keeps its own list.</summary>
        public static IReadOnlyCollection<eRace> AllowedRaces(eRealm realm, eCharacterClass characterClass,
            IReadOnlyCollection<eRace> eligible)
        {
            if (eligible == null || eligible.Count == 0)
                return eligible;
            if (realm == eRealm.Midgard)
            {
                eRace[] midgard = eligible.Where(race => race != eRace.Troll).ToArray();
                return midgard.Length > 0 ? midgard : eligible;
            }
            if (realm != eRealm.Albion)
                return eligible;

            IEnumerable<eRace> allowed = characterClass switch
            {
                eCharacterClass.Cleric or eCharacterClass.Friar or eCharacterClass.Paladin or eCharacterClass.Minstrel =>
                    eligible.Where(race => race == eRace.Briton),
                eCharacterClass.Sorcerer => eligible.Where(race => race == eRace.Inconnu),
                eCharacterClass.Armsman or eCharacterClass.Mercenary => eligible.Where(race => race is eRace.Briton or eRace.Highlander),
                _ => eligible,
            };
            if (!AlbionMages.Contains(characterClass))
                allowed = allowed.Where(race => race != eRace.Avalonian);

            eRace[] result = allowed.ToArray();
            return result.Length > 0 ? result : eligible;
        }
    }
}
