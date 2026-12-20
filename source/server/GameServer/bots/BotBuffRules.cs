namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-10-30, two rules for the buffs a bot casts that cost concentration:
    /// the caster's own dexterity buffs are cast on itself before the others (the rest then go in the usual order, as the concentration
    /// allows), and an acuity buff goes only to the classes that use acuity (casters, priests/healers and mana hybrids; owner
    /// 2026-12-20: healers use acuity too, not only the pure casters).
    /// </summary>
    public static class BotBuffRules
    {
        /// <summary>
        /// The dexterity buffs a bot can put on itself: the self ones, and the realm and group ones (a priest's
        /// "Blessed Agility" and the Dex/Quickness line are realm-target spells that can also be cast on the caster).
        /// A pet-only dexterity buff is not one of them.
        /// </summary>
        public static bool IsOwnDexterityBuff(Spell spell) =>
            spell != null && spell.SpellType is eSpellType.DexterityBuff or eSpellType.DexterityQuicknessBuff &&
            spell.Target is eSpellTarget.SELF or eSpellTarget.REALM or eSpellTarget.GROUP;

        /// <summary>
        /// Owner 2026-11-09: a Shaman casts its endurance regeneration buff (Earth Invigoration) before every other buff.
        /// </summary>
        public static bool CastsFirst(ICharacterClass characterClass, Spell spell) =>
            characterClass != null && (eCharacterClass)characterClass.ID == eCharacterClass.Shaman &&
            spell?.SpellType == eSpellType.EnduranceRegenBuff;

        /// <summary>The steps of the order a bot casts its buffs in (owner 2026-11-17); the rest is the last step.</summary>
        public const int StepOwnDexterity = 0, StepSpeed = 1, StepFirst = 2, StepDexterityQuickness = 3, StepStrengthConstitution = 4,
            StepAcuity = 5, StepConstitution = 6, StepDexterity = 7, StepStrength = 8, StepRest = 9, StepArmorFactor = 10;

        /// <summary>
        /// The order of the buffs, lowest step first, then the highest value (the caller): 1. its Dexterity and Dexterity/Quickness on
        /// itself (only the one it has), while it does not have them; 2. the speed, when the bot holds it; 3. the class's own first
        /// buff (the Shaman's endurance regeneration), on everyone; 4. Dexterity/Quickness, Strength/Constitution and acuity, in that
        /// order, on everyone who lacks them (the ones for itself, its realm or its group, not a pet's or an item's); then the single
        /// stat buffs, Constitution, Dexterity, Strength, in that order; 5. everything else; the armor factor buffs last. The target of
        /// step 1 is the caster (BotBrain.FindMissingMaintenanceTarget).
        /// </summary>
        public static int CastingStep(ICharacterClass characterClass, Spell spell, bool holdsSpeed, bool casterHasIt)
        {
            if (IsOwnDexterityBuff(spell) && !casterHasIt) return StepOwnDexterity;
            if (holdsSpeed && spell?.SpellType == eSpellType.SpeedEnhancement) return StepSpeed;
            if (CastsFirst(characterClass, spell)) return StepFirst;
            if (spell != null && spell.Target is eSpellTarget.SELF or eSpellTarget.REALM or eSpellTarget.GROUP)
                switch (spell.SpellType)
                {
                    case eSpellType.DexterityQuicknessBuff: return StepDexterityQuickness;
                    case eSpellType.StrengthConstitutionBuff: return StepStrengthConstitution;
                    case eSpellType.AcuityBuff: return StepAcuity;
                    case eSpellType.ConstitutionBuff: return StepConstitution;
                    case eSpellType.DexterityBuff: return StepDexterity;
                    case eSpellType.StrengthBuff: return StepStrength;
                }
            return spell?.SpellType is eSpellType.BaseArmorFactorBuff or eSpellType.SpecArmorFactorBuff or eSpellType.PaladinArmorFactorBuff
                ? StepArmorFactor : StepRest;
        }

        /// <summary>The pure casters (the mages): the only classes that get an acuity buff (owner 2026-10-30).</summary>
        public static readonly System.Collections.Generic.HashSet<eCharacterClass> PureCasters =
        [
            eCharacterClass.Wizard, eCharacterClass.Sorcerer, eCharacterClass.Cabalist, eCharacterClass.Necromancer,
            eCharacterClass.Theurgist,
            eCharacterClass.Eldritch, eCharacterClass.Enchanter, eCharacterClass.Mentalist, eCharacterClass.Animist,
            eCharacterClass.Bainshee,
            eCharacterClass.Runemaster, eCharacterClass.Spiritmaster, eCharacterClass.Bonedancer, eCharacterClass.Warlock,
        ];

        /// <summary>
        /// Acuity goes to every class whose acuity reaches its mana stat (casters, priests/healers and mana hybrids),
        /// not to pure melee classes or the stealthers excluded from acuity.
        /// </summary>
        public static bool UsesAcuity(ICharacterClass characterClass) =>
            characterClass != null && characterClass.ManaStat != eStat.UNDEFINED &&
            DOL.GS.PropertyCalc.StatCalculator.IsClassAffectedByAcuityAbility(characterClass);

        public static bool UsesAcuity(GameLiving living) => living switch
        {
            GamePlayer player => UsesAcuity(player.CharacterClass),
            IGamePlayer bot => UsesAcuity(bot.CharacterClass),
            _ => false,
        };

        /// <summary>
        /// Owner 2026-11-21: the attack speed buff of a realm (the Theurgist's Bolstering, the priests' Purity of Attack, the Druid's Hunter's): a
        /// buff with a cast time and no pulse, which the bots left uncast until now (no target was found for it).
        /// </summary>
        public static bool IsRealmCombatSpeedBuff(Spell spell) =>
            spell != null && spell.SpellType == eSpellType.CombatSpeedBuff && spell.Target == eSpellTarget.REALM && !spell.IsPulsing;

        /// <summary>The attack speed buff is wasted on a pure caster: it does not swing a weapon (owner 2026-11-21).</summary>
        public static bool IsPureCaster(ICharacterClass characterClass) =>
            characterClass != null && PureCasters.Contains((eCharacterClass)characterClass.ID);

        /// <summary>
        /// True when this buff is wasted on this target: an acuity buff for someone who does not use acuity, an attack speed buff for a pure
        /// caster.
        /// </summary>
        public static bool IsWastedOn(GameLiving target, Spell spell) =>
            spell?.SpellType == eSpellType.AcuityBuff && !UsesAcuity(target) ||
            IsRealmCombatSpeedBuff(spell) && IsPureCaster(target);

        private static bool IsPureCaster(GameLiving living) => living switch
        {
            GamePlayer player => IsPureCaster(player.CharacterClass),
            IGamePlayer bot => IsPureCaster(bot.CharacterClass),
            _ => false,
        };
    }
}
