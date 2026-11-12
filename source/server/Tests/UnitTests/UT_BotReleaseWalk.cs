using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_BotReleaseWalk
    {
        [Test]
        public void ALoneRvrBotThatReleasesInAFrontierDoesNotWalkBackToWhereItFell()
        {
            Assert.Multiple(() =>
            {
                Assert.That(GameBot.WalksBackAfterRelease(true, true, true, false), Is.False, "lone RvR bot, frontier: it resumes from the keep");
                Assert.That(GameBot.WalksBackAfterRelease(true, true, true, true), Is.True, "in a party it still returns to it");
                Assert.That(GameBot.WalksBackAfterRelease(true, false, true, false), Is.True, "outside a frontier release nothing changes");
                Assert.That(GameBot.WalksBackAfterRelease(true, true, false, false), Is.True, "a PvE bot nothing changes");
                Assert.That(GameBot.WalksBackAfterRelease(false, true, true, false), Is.False, "a party that disbanded never returns");
            });
        }
    }
}
