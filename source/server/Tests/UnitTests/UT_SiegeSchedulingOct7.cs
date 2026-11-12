using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Siege scheduling: relic sieges are the rarer event.</summary>
    [TestFixture]
    public class UT_SiegeSchedulingOct7
    {
        [Test]
        public void RelicSiegesAreTheRarerEvent() =>
            Assert.That(AutonomousRvrEventLayer.RelicSiegeShare, Is.LessThan(0.2).And.GreaterThan(0));
    }
}
