using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-25: the skill level calculator counts item, buff and realm-rank bonuses for GameBots too. It used to answer 0 for anything
    /// that was not a GamePlayer, so a level-50 stealth bot ran on its base specialization (34 to 38) whatever it carried and whatever its
    /// realm rank, and every other bot skill (weapons, magic, archery) was short of its equipment as well. The arithmetic and the
    /// player/bot guard are tested here; the world wiring is checked in the game.
    /// </summary>
    [TestFixture]
    public class UT_SkillLevelCalculator
    {
        [TestCase(0, 1)] [TestCase(1, 1)] [TestCase(49, 10)] [TestCase(50, 11)] [TestCase(51, 11)]
        public void TheItemCapIsLevelFivePlusOne(int level, int cap) =>
            Assert.That(SkillLevelCalculator.ItemCap(level), Is.EqualTo(cap));

        [TestCase(5, 50, 5)] [TestCase(11, 50, 11)] [TestCase(18, 50, 11)] [TestCase(18, 0, 1)] [TestCase(-3, 50, -3)]
        public void TheItemBonusIsCapped(int itemBonus, int level, int expected) =>
            Assert.That(SkillLevelCalculator.CappedItemBonus(itemBonus, level), Is.EqualTo(expected));

        [TestCase(5, 2, 25, 9)] [TestCase(0, 0, 0, 0)] [TestCase(11, 0, 43, 15)] [TestCase(0, 3, 19, 4)]
        public void TheSkillLevelAddsItemsBuffsAndRealmRank(int itemBonus, int buffBonus, int realmLevel, int expected) =>
            Assert.That(SkillLevelCalculator.Total(itemBonus, buffBonus, realmLevel), Is.EqualTo(expected));

        /// <summary>
        /// Owner 2026-11-29: a future change made for the bots must not remove the item and realm-rank bonus from real players.
        /// All Skills +11 and realm rank 4 (RealmLevel 38) give 11 + 3 = 14 to both.
        /// </summary>
        [Test]
        public void APlayerAndABotGetTheSameItemAndRealmSkillBonus()
        {
            TestPlayer player = Actor<TestPlayer>();
            player.RealmLevel = 38;

            TestBot bot = Actor<TestBot>();
            bot.RealmLevel = 38;

            SkillLevelCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValue(player, eProperty.Skill_Slashing), Is.EqualTo(14));
                Assert.That(calculator.CalcValue(bot, eProperty.Skill_Slashing), Is.EqualTo(14));
            });
        }

        private sealed class TestPlayer : GamePlayer
        {
            private TestPlayer() : base(null, null) { }
            public override byte Level { get; set; }
            public override int RealmLevel { get; set; }
        }

        private sealed class TestBot : GameBot
        {
            private TestBot() : base((OfflineWorldBotRecord)null) { }
            public override byte Level { get; set; }
        }

        private static T Actor<T>() where T : GameLiving
        {
            T actor = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            Field(typeof(GameLiving), actor, "<BaseBuffBonusCategory>k__BackingField", new PropertyIndexer());
            Field(typeof(GameLiving), actor, "<ItemBonus>k__BackingField", new PropertyIndexer());
            actor.Level = 50;
            actor.ItemBonus[eProperty.AllSkills] = 11;
            return actor;
        }

        private static void Field(Type type, object target, string name, object value) =>
            type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    }
}
