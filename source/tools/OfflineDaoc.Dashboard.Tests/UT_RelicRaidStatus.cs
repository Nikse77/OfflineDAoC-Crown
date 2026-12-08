using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-08: a relic keep under a relic raid stays among the active events in every phase of the raid.</summary>
    [TestFixture]
    public class UT_RelicRaidStatus
    {
        [TestCase("Relic raid - Siege", true)]
        [TestCase("Relic raid - MarchHome", true)]
        [TestCase("relic raid - Regroup", true)]
        [TestCase("Relic siege rally", false)]
        [TestCase("Secure", false)]
        [TestCase(null, false)]
        public void ARelicRaidStateIsRecognised(string? state, bool expected) =>
            Assert.That(RelicRaidStatus.IsRelicRaid(state), Is.EqualTo(expected));
    }
}
