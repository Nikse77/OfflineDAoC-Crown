using System.Collections.Generic;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-09: the end of a relic raid released only the raid's roster; its reinforcements stayed "Siege in progress"
    /// (17 of 30 groups at 21:52) and the ones with a paused regroup stood still. They are released by the event's end now.
    /// </summary>
    [TestFixture]
    public class UT_RaidEndReleases
    {
        private static readonly string[] Attackers = ["roster-1", "roster-2", "reinforcement-1", "reinforcement-2"];
        private static readonly string[] Defenders = ["defender-1"];
        private static readonly string[] Third = ["third-1"];

        [Test]
        public void ARaidReleasesItsReinforcementsButNotItsRoster() =>
            Assert.That(AutonomousRvrEventLayer.EndReleases(true, Attackers, Defenders, Third,
                    new HashSet<string> { "reinforcement-1", "reinforcement-2" }),
                Is.EquivalentTo(new[] { "reinforcement-1", "reinforcement-2", "defender-1", "third-1" }));

        [Test]
        public void AReinforcementThatLeftTheRaidIsNotReleasedByIt() =>
            Assert.That(AutonomousRvrEventLayer.EndReleases(true, ["roster-1"], Defenders, Third, new HashSet<string> { "reinforcement-1" }),
                Is.EquivalentTo(new[] { "defender-1", "third-1" }));

        [Test]
        public void ARaidWithoutReinforcementsReleasesAsBefore() =>
            Assert.That(AutonomousRvrEventLayer.EndReleases(true, Attackers, Defenders, Third, new HashSet<string>()),
                Is.EquivalentTo(new[] { "defender-1", "third-1" }));

        [Test]
        public void ASiegeReleasesEveryForceAsBefore() =>
            Assert.That(AutonomousRvrEventLayer.EndReleases(false, Attackers, Defenders, Third, new HashSet<string>()),
                Is.EquivalentTo(new[] { "roster-1", "roster-2", "reinforcement-1", "reinforcement-2", "defender-1", "third-1" }));
    }
}
