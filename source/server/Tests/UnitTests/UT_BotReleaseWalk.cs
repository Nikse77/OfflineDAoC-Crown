using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_BotReleaseWalk
    {
        [Test]
        public void ABotWithNoPartyThatReleasesInAFrontierPicksItsNextTaskFromTheKeep()
        {
            Assert.Multiple(() =>
            {
                Assert.That(GameBot.ReturnsAfterRelease(true, true, false), Is.False, "no party, frontier: it picks its next task from the keep");
                Assert.That(GameBot.ReturnsAfterRelease(true, true, true), Is.True, "in a party it still returns to it (it waits at the keep for the leader)");
                Assert.That(GameBot.ReturnsAfterRelease(true, false, false), Is.True, "outside a frontier nothing changes");
                Assert.That(GameBot.ReturnsAfterRelease(true, false, true), Is.True);
                Assert.That(GameBot.ReturnsAfterRelease(false, true, false), Is.False, "a party that disbanded never returns");
                Assert.That(GameBot.ReturnsAfterRelease(false, false, true), Is.False);
            });
        }
    }
}
