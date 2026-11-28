using System.Reflection;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-28: /quit waits five seconds for every player, whatever the last combat.</summary>
    [TestFixture]
    public class UT_QuitTimer
    {
        [Test]
        public void QuitAlwaysCalculatesFiveSeconds()
        {
            MethodInfo duration = typeof(GamePlayer.QuitTimer).GetMethod("CalculateQuitDuration",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(duration, Is.Not.Null);

            Assert.Multiple(() =>
            {
                Assert.That((int)duration.Invoke(null, new object[] { 0L }), Is.EqualTo(5), "no recent combat");
                Assert.That((int)duration.Invoke(null, new object[] { GameLoop.GameLoopTime }), Is.EqualTo(5), "just fought");
                Assert.That((int)duration.Invoke(null, new object[] { GameLoop.GameLoopTime - 120_000L }), Is.EqualTo(5), "combat long ago");
            });
        }
    }
}
