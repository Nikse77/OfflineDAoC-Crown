using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-13: gamebots carry bit 0x80 of the NPC create flags3 byte; the quest bits stay as they are.</summary>
    [TestFixture]
    public class UT_BotNameCategory
    {
        [TestCase((byte)0x00, true, (byte)0x80)]
        [TestCase((byte)0x00, false, (byte)0x00)]
        [TestCase((byte)0x23, true, (byte)0xA3)]
        [TestCase((byte)0x23, false, (byte)0x23)]
        public void OnlyAGameBotGetsTheBit(byte flags3, bool isGameBot, byte expected) =>
            Assert.That(BotNameCategory.Flags3(flags3, isGameBot), Is.EqualTo(expected));

        [Test]
        public void TheBitIsNoneOfTheQuestBits() =>
            Assert.That(BotNameCategory.Flags3Bit & (0x01 | 0x02 | 0x20), Is.Zero, "Lesson 0x01, Lore 0x02, Pending 0x20");
    }
}
