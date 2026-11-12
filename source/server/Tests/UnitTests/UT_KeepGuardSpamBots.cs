using DOL.GS;
using DOL.GS.Keeps;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_KeepGuardSpamBots
    {
        [Test]
        public void ALivingBotOfAnotherRealmIsCountedAsAnEnemyInTheGuardDeathMessage()
        {
            Assert.That(GameKeepGuard.CountsAsEnemyBot(true, eRealm.Midgard, eRealm.Albion), Is.True);
            Assert.That(GameKeepGuard.CountsAsEnemyBot(true, eRealm.Albion, eRealm.Albion), Is.False, "a bot of the keep's own realm is no enemy");
            Assert.That(GameKeepGuard.CountsAsEnemyBot(false, eRealm.Midgard, eRealm.Albion), Is.False, "a dead bot is not counted");
            Assert.That(GameKeepGuard.CountsAsEnemyBot(true, eRealm.None, eRealm.Albion), Is.False);
        }
    }
}
