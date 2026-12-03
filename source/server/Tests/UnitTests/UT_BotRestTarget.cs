using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-03: a friendly target left after a heal or buff must not block a
    /// bot's rest; only a target the server rules would let it attack does.
    /// </summary>
    [TestFixture]
    public class UT_BotRestTarget
    {
        [Test]
        public void OnlyAnAttackableTargetBlocksRest()
        {
            GamePlayer friendly = (GamePlayer) RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));

            Assert.That(GameBot.TargetBlocksRest(null, true), Is.False, "no target");
            Assert.That(GameBot.TargetBlocksRest(friendly, false), Is.False, "a friendly target");
            Assert.That(GameBot.TargetBlocksRest(friendly, true), Is.True, "an attackable target");
        }
    }
}
