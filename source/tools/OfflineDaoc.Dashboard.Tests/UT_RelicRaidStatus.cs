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

        // Owner 2026-12-08: STOP EVENT for running expeditions and a relic keep under a running relic raid only.
        [TestCase("Dragon", "Muster", true, true)]
        [TestCase("Neutral raid", "Running", true, true)]
        [TestCase("Relic keep", "Relic raid - Regroup", true, true)]
        [TestCase("Relic keep", "SIEGE — ongoing", true, false)]
        [TestCase("Keep", "SIEGE — ongoing", true, false)]
        [TestCase("Relic keep", "Relic raid - Siege", false, false)]
        [TestCase("Dragon", "Ready", false, false)]
        public void OnlyRunningExpeditionsAndRelicRaidsCanBeStopped(string kind, string state, bool active, bool expected) =>
            Assert.That(RelicRaidStatus.CanStop(kind, state, active), Is.EqualTo(expected));
    }
}
