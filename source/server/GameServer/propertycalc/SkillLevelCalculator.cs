using System;

namespace DOL.GS.PropertyCalc
{
    /// <summary>
    /// The Skill Level calculator
    /// 
    /// BuffBonusCategory1 is used for buffs, uncapped
    /// BuffBonusCategory2 unused
    /// BuffBonusCategory3 unused
    /// BuffBonusCategory4 unused
    /// BuffBonusMultCategory1 unused
    ///
    /// Owner 2026-11-25: players and GameBots share it. It used to answer 0 for anything that was not a GamePlayer, so a bot's skill level was
    /// its base specialization whatever it carried or how many realm ranks it had (a level-50 stealth bot: 34 to 38, no item and no realm
    /// bonus at all). The gamebot's own items put their bonuses exactly like a player's (GameBot.RefreshItemBonuses, the same eProperty).
    ///
    /// Owner 2026-11-29: GamePlayer does not implement IGamePlayer (only GameBot does), so an IGamePlayer-only check left real players at 0:
    /// the Specializations window showed no item or realm-rank bonus. Accept both; ItemBonus and BaseBuffBonusCategory are on GameLiving.
    /// </summary>
    [PropertyCalculator(eProperty.Skill_First, eProperty.Skill_Last)]
    public class SkillLevelCalculator : PropertyCalculator
    {
        public SkillLevelCalculator() {}

        /// <summary>True for a real player or a player-like bot. Pure.</summary>
        public static bool IsPlayerLike(GameLiving living) => living is GamePlayer || living is IGamePlayer;

        public override int CalcValue(GameLiving living, eProperty property)
        {
            if (!IsPlayerLike(living))
                return 0;

            int itemBonus = CalcValueFromItems(living, property);
            int buffBonus = living.BaseBuffBonusCategory[property];
            int realmLevel = living is GamePlayer player ? player.RealmLevel : ((IGamePlayer)living).RealmLevel;
            return Total(itemBonus, buffBonus, realmLevel);
        }

        /// <summary>The item bonus cap of a level (level / 5 + 1), the same for a player and for a bot. Pure.</summary>
        public static int ItemCap(int level) => level / 5 + 1;

        /// <summary>The item bonus after the cap. Pure.</summary>
        public static int CappedItemBonus(int itemBonus, int level) => Math.Min(itemBonus, ItemCap(level));

        /// <summary>The skill level a base specialization grows by: items, buffs and the realm rank. Pure.</summary>
        public static int Total(int itemBonus, int buffBonus, int realmLevel) => itemBonus + buffBonus + realmLevel / 10;

        public override int CalcValueFromItems(GameLiving living, eProperty property)
        {
            if (!IsPlayerLike(living))
                return 0;

            int itemBonus = living.ItemBonus[property];

            if (SkillBase.CheckPropertyType(property, ePropertyType.SkillMeleeWeapon))
                itemBonus += living.ItemBonus[eProperty.AllMeleeWeaponSkills];

            if (SkillBase.CheckPropertyType(property, ePropertyType.SkillMagical))
                itemBonus += living.ItemBonus[eProperty.AllMagicSkills];

            if (SkillBase.CheckPropertyType(property, ePropertyType.SkillDualWield))
                itemBonus += living.ItemBonus[eProperty.AllDualWieldingSkills];

            if (SkillBase.CheckPropertyType(property, ePropertyType.SkillArchery))
                itemBonus += living.ItemBonus[eProperty.AllArcherySkills];

            itemBonus += living.ItemBonus[eProperty.AllSkills];
            return CappedItemBonus(itemBonus, living.Level);
        }
    }
}
