using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-02: the patched client reads bit 0x80 of the health
    /// byte in ObjectUpdate (0xA1) as "GameBot seated". The low seven bits stay
    /// the normal 0..100 health percentage.</summary>
    [TestFixture]
    public class UT_BotClientSitVisual
    {
        [TestCase(0, false, 0)]
        [TestCase(1, false, 1)]
        [TestCase(100, false, 100)]
        [TestCase(0, true, 128)]
        [TestCase(37, true, 165)]
        [TestCase(100, true, 228)]
        public void SittingUsesTheUnusedHealthBit(int healthPercent, bool sitting, int expected)
        {
            Assert.That(GameBot.ClientHealthByte(healthPercent, sitting), Is.EqualTo((byte) expected));
        }

        [Test]
        public void HealthIsClampedToTheSevenLowBits()
        {
            Assert.That(GameBot.ClientHealthByte(200, sitting: false), Is.EqualTo((byte) 100));
            Assert.That(GameBot.ClientHealthByte(-5, sitting: true), Is.EqualTo((byte) 128));
        }

        [Test]
        public void ADuelBlocksTheSeatedPoseForTheBotAndItsLeader()
        {
            GamePlayer starter = (GamePlayer) RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GamePlayer target = (GamePlayer) RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GamePlayer bystander = (GamePlayer) RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameDuel duel = new(starter, target);
            starter.OnDuelStart(duel);
            target.OnDuelStart(duel);

            Assert.Multiple(() =>
            {
                Assert.That(GameBot.DuelBlocksClientSit(starter, null), Is.True);
                Assert.That(GameBot.DuelBlocksClientSit(null, starter), Is.True);
                Assert.That(GameBot.DuelBlocksClientSit(bystander, target), Is.True);
                Assert.That(GameBot.DuelBlocksClientSit(bystander, null), Is.False);
            });
        }
    }
}
