using DOL.GS;
using NUnit.Framework;
using static DOL.GS.AutonomousRvrEventLayer;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-07 (relic raid, C4d): a muster leg counts a bot within 600 of its point, a march leg arrives within 1,500.</summary>
    [TestFixture]
    public class UT_RaidLeg
    {
        [TestCase(true, 600f, RaidLegKind.Muster, true)]
        [TestCase(true, 601f, RaidLegKind.Muster, false)]
        [TestCase(true, 1_500f, RaidLegKind.March, true)]
        [TestCase(true, 1_501f, RaidLegKind.March, false)]
        [TestCase(false, 0f, RaidLegKind.Muster, false)]
        [TestCase(false, 0f, RaidLegKind.March, false)]
        public void AtTheLeg(bool sameRegion, float distance, RaidLegKind kind, bool expected) =>
            Assert.That(IsAtRaidLeg(sameRegion, distance, kind), Is.EqualTo(expected));

        /// <summary>Owner 2026-12-14: the dragon raid's legs stop on their marker (150), the relic raid keeps 1,500.</summary>
        [Test]
        public void DragonMarkerLegsArriveAtTheMarker()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RaidLegMarkerArrivalRadius, Is.EqualTo(150));
                Assert.That(IsAtRaidLeg(true, 150f, RaidLegKind.March, RaidLegMarkerArrivalRadius), Is.True);
                Assert.That(IsAtRaidLeg(true, 151f, RaidLegKind.March, RaidLegMarkerArrivalRadius), Is.False);
                Assert.That(new RaidLeg(1, RaidLegKind.March, "leg", 1, 0, 0, 0).ArrivalRadius, Is.EqualTo(RaidLegArrivalRadius));
                Assert.That(new RaidLeg(1, RaidLegKind.March, "leg", 1, 0, 0, 0,
                    ArrivalRadius: RaidLegMarkerArrivalRadius).ArrivalRadius, Is.EqualTo(RaidLegMarkerArrivalRadius));
            });
        }

        /// <summary>Owner 2026-12-14: the three dragon legs (front, inner pause, re-entry) ask for the 150-unit marker radius;
        /// the relic raid keeps the default 1,500.</summary>
        [Test]
        public void TheDragonRaidStopsOnItsMarkersAndTheRelicRaidDoesNot()
        {
            string root = TestContext.CurrentContext.TestDirectory;
            string project = System.IO.Path.Combine(root, "GameServer", "GameServer.csproj");
            while (root != null && !System.IO.File.Exists(project))
            {
                root = System.IO.Path.GetDirectoryName(root);
                if (root != null)
                    project = System.IO.Path.Combine(root, "GameServer", "GameServer.csproj");
            }
            Assert.That(root, Is.Not.Null, "GameServer sources not found");
            string dragon = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "GameServer", "bots", "autonomous", "raids", "DragonRaid.cs"));
            string relic = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "GameServer", "bots", "autonomous", "raids", "RelicRaid.cs"));
            Assert.Multiple(() =>
            {
                Assert.That(System.Text.RegularExpressions.Regex.Matches(dragon, @"RaidLegMarkerArrivalRadius").Count, Is.EqualTo(3),
                    "front, inner pause and re-entry legs");
                Assert.That(relic, Does.Not.Contain("RaidLegMarkerArrivalRadius"));
            });
        }

        /// <summary>Owner 2026-12-09: Yselisbeth under the Castle Excalibur pad, 120 units away on the map and 541 below it.</summary>
        [Test]
        public void TheCarrierUnderThePadWalksOn()
        {
            float distance = System.Numerics.Vector3.Distance(new(601430, 430694, 5955), new(601545, 430727, 6496));
            Assert.Multiple(() =>
            {
                Assert.That(CarrierWalksOnToPad(true, distance), Is.True);
                Assert.That(CarrierWalksOnToPad(true, 150f), Is.False);
                Assert.That(CarrierWalksOnToPad(false, distance), Is.False);
            });
        }

        /// <summary>
        /// Owner 2026-12-12: a leg that ends at a keep (relic keep, portal outpost, border keep, home shrine) keeps the keep approach;
        /// any other leg (before a dragon's lair, a fallen relic, an escorted player) is walked to its placeholder's point. The first
        /// dragon raid stood 1,800 units from "before Golestandt's lair", out of the 1,500 that reach a leg.
        /// </summary>
        [TestCase(RaidLegKind.March, false, true)]
        [TestCase(RaidLegKind.Muster, false, true)]
        [TestCase(RaidLegKind.March, true, false)]
        [TestCase(RaidLegKind.Muster, true, false)]
        [TestCase(RaidLegKind.Engage, false, true)]
        public void OnlyALegAwayFromAKeepGoesToItsExactPoint(RaidLegKind kind, bool atKeep, bool expected) =>
            Assert.That(GoesToExactPoint(new RaidLeg(1, kind, "leg", 1, 390975, 749650, 372, AtKeep: atKeep)), Is.EqualTo(expected));

        [Test]
        public void ALegIsNotAtAKeepUnlessItsMakerSaysSo() => Assert.Multiple(() =>
        {
            Assert.That(new RaidLeg(1, RaidLegKind.March, "before Golestandt's lair", 1, 390975, 749650, 372).AtKeep, Is.False);
            Assert.That(GoesToExactPoint(null), Is.False);
        });

        /// <summary>Owner 2026-12-13: only the dragon front leg asks for the two-minute buff pause; relic legs keep no hold.</summary>
        [Test]
        public void OnlyTheDragonFrontLegAsksForABuffHold() => Assert.Multiple(() =>
        {
            var front = new RaidLeg(1, RaidLegKind.March, "before Golestandt's lair", 1, 390975, 749650, 372,
                HoldMilliseconds: 120_000, NoKeepApproach: true);
            var relic = new RaidLeg(1, RaidLegKind.March, "relic keep muster", 1, 1000, 2000, 3000, AtKeep: true);
            Assert.That(front.HoldMilliseconds, Is.EqualTo(120_000));
            Assert.That(front.NoKeepApproach, Is.True);
            Assert.That(relic.HoldMilliseconds, Is.Zero);
            Assert.That(relic.NoKeepApproach, Is.False);
            Assert.That(new RaidLegStatus(1, RaidLegKind.March, true, 0, 0, []).HoldUntilTick, Is.Zero);
        });

        /// <summary>The relic raid's keep legs say they are at a keep; the fallen relic and the escort do not.</summary>
        [Test]
        public void TheRelicRaidMarksItsKeepLegs()
        {
            string root = TestContext.CurrentContext.TestDirectory;
            string project = System.IO.Path.Combine(root, "GameServer", "GameServer.csproj");
            while (root != null && !System.IO.File.Exists(project))
            {
                root = System.IO.Path.GetDirectoryName(root);
                if (root != null)
                    project = System.IO.Path.Combine(root, "GameServer", "GameServer.csproj");
            }
            Assert.That(root, Is.Not.Null, "GameServer sources not found");
            string relic = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "GameServer", "bots", "autonomous", "raids", "RelicRaid.cs"));
            string layer = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "GameServer", "bots", "autonomous", "AutonomousRvrEventLayer.Raid.cs"));
            Assert.Multiple(() =>
            {
                Assert.That(System.Text.RegularExpressions.Regex.Matches(relic, @"atKeep: true").Count, Is.EqualTo(3), "keep muster, portal, border muster");
                Assert.That(relic, Does.Match(@"the fallen \{relic\.Name\}"",\s*relic\.CurrentRegionID, relic\.X, relic\.Y, relic\.Z, now\);"));
                Assert.That(layer, Does.Contain("SetRaidLeg(raidId, RaidLegKind.March, name, region, x, y, z, now, atKeep: true)"), "home shrine");
            });
        }
    }
}
