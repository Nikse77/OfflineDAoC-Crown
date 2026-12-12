using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-12: only GM characters may keep a custom base speed; everyone else uses the default.</summary>
    [TestFixture]
    public class UT_PlayerBaseSpeed
    {
        [TestCase(false, 999, GamePlayer.BASE_RUN_SPEED)]
        [TestCase(false, 191, GamePlayer.BASE_RUN_SPEED)]
        [TestCase(false, GamePlayer.BASE_RUN_SPEED, GamePlayer.BASE_RUN_SPEED)]
        [TestCase(false, 0, GamePlayer.BASE_RUN_SPEED)]
        [TestCase(true, 999, 999)]
        [TestCase(true, 191, GamePlayer.BASE_RUN_SPEED)]
        [TestCase(true, GamePlayer.BASE_RUN_SPEED, GamePlayer.BASE_RUN_SPEED)]
        [TestCase(true, 0, 0)]
        public void OnlyAGameMasterKeepsAStoredBaseSpeed(bool gameMaster, int stored, int expected) =>
            Assert.That(GamePlayer.BaseSpeedFor(gameMaster, stored), Is.EqualTo((short) expected));
    }
}
