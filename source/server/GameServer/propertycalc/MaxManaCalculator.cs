using System;

namespace DOL.GS.PropertyCalc
{
    /// <summary>
    /// The Power Pool calculator
    /// 
    /// BuffBonusCategory1 unused
    /// BuffBonusCategory2 unused
    /// BuffBonusCategory3 unused
    /// BuffBonusCategory4 unused
    /// BuffBonusMultCategory1 unused
    /// </summary>
    [PropertyCalculator(eProperty.MaxMana)]
    public class MaxManaCalculator : PropertyCalculator
    {
        public MaxManaCalculator() {}

        public override int CalcValue(GameLiving living, eProperty property)
        {
            ICharacterClass characterClass;
            bool champion;
            int championLevel;

            switch (living)
            {
                case GamePlayer player:
                    characterClass = player.CharacterClass;
                    champion = player.Champion;
                    championLevel = player.ChampionLevel;
                    break;
                case IGamePlayer bot:
                    characterClass = bot.CharacterClass;
                    champion = bot.Champion;
                    championLevel = bot.ChampionLevel;
                    break;
                default:
                    return 0;
            }

            // NPC-backed playerbots use the same modified stat and capped
            // equipment/ability bonuses as human characters, not a bare pool.
            if (!TryGetManaRule(characterClass, champion, championLevel, out eStat manaStat, out bool championBaseMana))
                return 0;

            int manaBase = living switch
            {
                GamePlayer player => championBaseMana
                    ? player.CalculateMaxMana(player.Level, 0)
                    : player.CalculateMaxMana(player.Level, player.GetModified((eProperty) manaStat)),
                IGamePlayer bot => championBaseMana
                    ? bot.CalculateMaxMana(bot.Level, 0)
                    : bot.CalculateMaxMana(bot.Level, living.GetModified((eProperty) manaStat)),
                _ => 0,
            };

            return ApplyBonuses(living, manaBase);
        }

        /// <summary>
        /// Same mana-pool rule for players and gamebots: the class mana stat, the Vampiir's
        /// strength (its class has no mana stat), or the flat champion pool.
        /// </summary>
        public static bool TryGetManaRule(ICharacterClass characterClass, bool champion, int championLevel,
            out eStat manaStat, out bool championBaseMana)
        {
            manaStat = eStat.UNDEFINED;
            championBaseMana = false;

            if (characterClass == null)
                return false;

            if (characterClass.ManaStat is not eStat.UNDEFINED)
            {
                manaStat = characterClass.ManaStat;
                return true;
            }

            if ((eCharacterClass) characterClass.ID is eCharacterClass.Vampiir)
            {
                manaStat = eStat.STR;
                return true;
            }

            if (champion && championLevel > 0)
            {
                championBaseMana = true;
                return true;
            }

            return false;
        }

        private static int ApplyBonuses(GameLiving living, int manaBase)
        {
            int flatItemBonusCap = living.Level / 2 + 1;
            int poolItemBonusCap = living.Level / 2 + Math.Min(living.ItemBonus[eProperty.PowerPoolCapBonus], living.Level);
            int flatItemBonus = Math.Min(flatItemBonusCap, living.ItemBonus[eProperty.MaxMana]); // Pre-ToA flat bonus.
            int poolItemBonus = Math.Min(poolItemBonusCap, living.ItemBonus[eProperty.PowerPool]); // ToA bonus.
            int flatAbilityBonus = living.AbilityBonus[eProperty.MaxMana]; // New Ethereal Bond.
            int poolAbilityBonus = living.AbilityBonus[eProperty.PowerPool]; // Old Ethereal Bond.

            double result = manaBase;
            result *= 1 + poolAbilityBonus * 0.01;
            result += flatItemBonus + flatAbilityBonus;
            result *= 1 + poolItemBonus * 0.01;
            return (int) result;
        }
    }
}
