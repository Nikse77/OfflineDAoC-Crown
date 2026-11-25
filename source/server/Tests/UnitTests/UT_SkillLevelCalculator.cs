using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-25: the skill level calculator counts item, buff and realm-rank bonuses for GameBots too. It used to answer 0 for anything
    /// that was not a GamePlayer, so a level-50 stealth bot ran on its base specialization (34 to 38) whatever it carried and whatever its
    /// realm rank, and every other bot skill (weapons, magic, archery) was short of its equipment as well.
    /// </summary>
    [TestFixture]
    public class UT_SkillLevelCalculator
    {
        private sealed class SkillBot : GameBot
        {
            private SkillBot() : base((DOL.Database.OfflineWorldBotRecord)null) { }

            // The NPC's Level setter rebuilds the bot's stats (`this is GameBot` runs RebuildPlayerBaseStats), which an unobserved body
            // cannot survive; the calculator only reads the number, through IGamePlayer.Level, which this property satisfies.
            public new byte Level { get; set; }
        }

        private sealed class PlainCreature : GameNPC
        {
            public PlainCreature() { }
        }

        private static T Unobserved<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

        [Test]
        public void ABotAddsItsItemsItsBuffsAndItsRealmRanks()
        {
            SkillBot bot = Unobserved<SkillBot>();
            bot.ItemBonus[eProperty.Skill_Stealth] = 5;
            bot.BaseBuffBonusCategory[eProperty.Skill_Stealth] = 2;
            bot.RealmLevel = 25;

            // A level-50 stealth bot would add its 35 base spec outside the calculator: 5 item + 2 buff + 25/10.
            Assert.That(new SkillLevelCalculator().CalcValue(bot, eProperty.Skill_Stealth), Is.EqualTo(9));
        }

        [Test]
        public void TheItemBonusOfABotIsCappedLikeAPlayers()
        {
            SkillBot bot = Unobserved<SkillBot>();
            bot.Level = 50;
            bot.ItemBonus[eProperty.Skill_Stealth] = 9;
            bot.ItemBonus[eProperty.AllSkills] = 9;

            Assert.That(new SkillLevelCalculator().CalcValueFromItems(bot, eProperty.Skill_Stealth), Is.EqualTo(11),
                "level 50/5 + 1, as for a player");
        }

        [Test]
        public void ABotWithNoItemsNoBuffsAndNoRealmRanksAddsNothing()
        {
            SkillBot bot = Unobserved<SkillBot>();
            Assert.That(new SkillLevelCalculator().CalcValue(bot, eProperty.Skill_Stealth), Is.Zero);
        }

        [Test]
        public void AnOrdinaryCreatureHasNoSkillBonus()
        {
            PlainCreature creature = Unobserved<PlainCreature>();
            creature.ItemBonus[eProperty.Skill_Stealth] = 5;

            Assert.That(new SkillLevelCalculator().CalcValue(creature, eProperty.Skill_Stealth), Is.Zero);
            Assert.That(new SkillLevelCalculator().CalcValueFromItems(creature, eProperty.Skill_Stealth), Is.Zero);
        }
    }
}
