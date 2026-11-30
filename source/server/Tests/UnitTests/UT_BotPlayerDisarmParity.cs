using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots cannot start an attack while disarmed.</summary>
    [TestFixture]
    public class UT_BotPlayerDisarmParity
    {
        [Test]
        public void PlayerAndBotAreBlockedWhileDisarmed()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));

            player.CurrentRegion = NewRegion();
            bot.CurrentRegion = NewRegion();
            player.DisarmedTime = long.MaxValue;
            bot.DisarmedTime = long.MaxValue;

            Assert.Multiple(() =>
            {
                Assert.That(AttackComponent.BlocksAttackWhileDisarmed(player), Is.True);
                Assert.That(AttackComponent.BlocksAttackWhileDisarmed(bot), Is.True);
            });

            player.DisarmedTime = 0;
            bot.DisarmedTime = 0;

            Assert.Multiple(() =>
            {
                Assert.That(AttackComponent.BlocksAttackWhileDisarmed(player), Is.False);
                Assert.That(AttackComponent.BlocksAttackWhileDisarmed(bot), Is.False);
            });
        }

        private static Region NewRegion() => new TestRegion();

        private sealed class TestRegion : Region
        {
            public TestRegion() : base(null) { }
        }
    }
}
