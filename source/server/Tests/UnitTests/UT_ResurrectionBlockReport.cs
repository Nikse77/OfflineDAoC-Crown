using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-18: AUTONOMOUS_RESURRECTION_BLOCKED reports only a refused cast; every other reason is a normal wait.</summary>
    [TestFixture]
    public class UT_ResurrectionBlockReport
    {
        [TestCase("casting another spell")] [TestCase("being interrupted")] [TestCase("under attack")]
        [TestCase("not enough power to cast (45/78)")] [TestCase("not enough power for the reservation (93/214 of 428)")]
        [TestCase("another resurrection is already pending on the corpse")]
        [TestCase("the shared reservation refused (another resurrector holds it, or healers are needed for combat)")]
        [TestCase("no line of sight to the corpse")] [TestCase("crowd controlled or silenced")] [TestCase("resurrection on recast")]
        [TestCase("another cast was already queued")] [TestCase(null)] [TestCase("")]
        public void TheNormalWaitsAreNotReported(string reason) =>
            Assert.That(BotGroupSupport.IsReportableResurrectionBlock(reason), Is.False);

        [Test] public void ARefusedCastIsReported() =>
            Assert.That(BotGroupSupport.IsReportableResurrectionBlock(BotGroupSupport.BlockCastRefused), Is.True);
    }
}
