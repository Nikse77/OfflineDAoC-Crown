using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-25: the skill level calculator counts item, buff and realm-rank bonuses for GameBots too. It used to answer 0 for anything
    /// that was not a GamePlayer, so a level-50 stealth bot ran on its base specialization (34 to 38) whatever it carried and whatever its
    /// realm rank, and every other bot skill (weapons, magic, archery) was short of its equipment as well. The arithmetic is tested here; the
    /// wiring to a real bot needs a world and is checked in the game.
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

        /// <summary>Owner 2026-11-29: GamePlayer does not implement IGamePlayer; the guard must still accept a real player.</summary>
        [Test]
        public void ARealPlayerIsPlayerLike()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            Assert.That(SkillLevelCalculator.IsPlayerLike(player), Is.True);
        }
    }
}
