using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-10-31, step 3 of the RvR plan, and 2026-11-08: at most three patrol groups of a realm per zone; the portal
    /// zones fill first (Emain, Odin, Hadrian, in turn), then the zones that border them, then the other frontier zones at
    /// random; a group with no zone left has no patrol.
    /// </summary>
    [TestFixture]
    public class UT_RvrPatrolZones
    {
        private static readonly AutonomousRvrRoamZones.PatrolZone Emain = new(200, 214), Odin = new(100, 115), Hadrian = new(1, 15);

        private static List<AutonomousRvrRoamZones.PatrolZone?> Fill(int groups, Random random)
        {
            var counts = new Dictionary<AutonomousRvrRoamZones.PatrolZone, int>();
            var order = new List<AutonomousRvrRoamZones.PatrolZone?>();
            for (int i = 0; i < groups; i++)
            {
                var zone = AutonomousRvrRoamZones.ChooseZone(counts, random);
                order.Add(zone);
                if (zone.HasValue) counts[zone.Value] = counts.GetValueOrDefault(zone.Value) + 1;
            }
            return order;
        }

        [Test]
        public void TheOrderIsEmainThenOdinThenHadrian() =>
            Assert.That(AutonomousRvrRoamZones.PatrolOrder, Is.EqualTo(new ushort[] { 200, 100, 1 }));

        [Test]
        public void TheFirstGroupsGoToEmainThenOdinThenHadrianAndThenAgainFromEmain() =>
            Assert.That(Fill(7, new Random(1)), Is.EqualTo(new AutonomousRvrRoamZones.PatrolZone?[] { Emain, Odin, Hadrian, Emain, Odin, Hadrian, Emain }));

        [Test]
        public void ThePortalZonesHoldThreeGroupsEachAndTheBorderingZonesTakeTheNextNine()
        {
            var zones = Fill(18, new Random(1));

            Assert.That(zones.Take(9).GroupBy(z => z).Select(g => g.Count()), Is.All.EqualTo(3));
            Assert.That(zones.Take(9).Select(z => z.Value), Is.EquivalentTo(AutonomousRvrRoamZones.PortalZones.SelectMany(z => new[] { z, z, z })));
            Assert.That(zones.Skip(9).Select(z => z.Value), Is.EquivalentTo(AutonomousRvrRoamZones.BorderingZones.SelectMany(z => new[] { z, z, z })));
            Assert.That(zones.Skip(9).Take(3).Select(z => z.Value), Is.EqualTo(new AutonomousRvrRoamZones.PatrolZone[] { new(200, 212), new(100, 113), new(1, 14) }));
        }

        [Test]
        public void AfterEighteenGroupsTheOtherFrontierZonesAreFilledAtRandomAndTheThirtySeventhHasNoPatrol()
        {
            var zones = Fill(37, new Random(7));

            Assert.That(zones.Skip(18).Take(18).Select(z => z.Value), Is.All.AnyOf(AutonomousRvrRoamZones.OtherZones.Cast<object>().ToArray()));
            Assert.That(zones.Skip(18).Take(18).GroupBy(z => z).Select(g => g.Count()), Is.All.EqualTo(3));
            Assert.That(zones[36], Is.Null, "every zone holds three groups: the group is free for the other RvR work");
        }

        [Test]
        public void AFreedZoneIsFilledBeforeAnyOther()
        {
            var counts = new Dictionary<AutonomousRvrRoamZones.PatrolZone, int> { [Emain] = 3, [Odin] = 2, [Hadrian] = 3 };

            Assert.That(AutonomousRvrRoamZones.ChooseZone(counts, new Random(1)), Is.EqualTo(Odin));
        }

        [Test]
        public void AForceKeepsItsZoneAndTheRealmsShareThemSeparately()
        {
            long now = 1_000_000;
            string a = "test-rvr-a", b = "test-rvr-b", c = "test-rvr-c", d = "test-rvr-d";
            var first = AutonomousRvrRoamZones.PatrolZoneFor(a, eRealm.Albion, now);
            var second = AutonomousRvrRoamZones.PatrolZoneFor(b, eRealm.Albion, now);
            var third = AutonomousRvrRoamZones.PatrolZoneFor(c, eRealm.Albion, now);

            Assert.That(new[] { first.Value, second.Value, third.Value }, Is.EquivalentTo(AutonomousRvrRoamZones.PortalZones), "three Albion forces cover the three zones");
            Assert.That(AutonomousRvrRoamZones.PatrolZoneFor(a, eRealm.Albion, now + 60_000), Is.EqualTo(first), "a force keeps its zone");
            Assert.That(AutonomousRvrRoamZones.PatrolZoneFor(d, eRealm.Midgard, now), Is.EqualTo(Emain), "another realm starts from Emain again");
            foreach (string force in new[] { a, b, c, d }) AutonomousRvrRoamZones.Release(force);
        }

        [Test]
        public void AForceKeepsItsZoneForHoursAndLeavesItOnlyWhenItsGroupEnds()
        {
            long now = 5_000_000;
            string a = "test-hold-a", b = "test-hold-b", c = "test-hold-c", d = "test-hold-d";
            var first = AutonomousRvrRoamZones.PatrolZoneFor(a, eRealm.Hibernia, now);
            AutonomousRvrRoamZones.PatrolZoneFor(b, eRealm.Hibernia, now);
            AutonomousRvrRoamZones.PatrolZoneFor(c, eRealm.Hibernia, now);

            // three hours later, with no request in between (a long siege), it still has its zone
            Assert.That(AutonomousRvrRoamZones.PatrolZoneFor(a, eRealm.Hibernia, now + 3 * 60 * 60_000L), Is.EqualTo(first));

            AutonomousRvrRoamZones.Release(a);
            Assert.That(AutonomousRvrRoamZones.PatrolZoneFor(d, eRealm.Hibernia, now + 3 * 60 * 60_000L), Is.EqualTo(first),
                "the zone its group left is the first to be filled again");
            foreach (string force in new[] { a, b, c, d }) AutonomousRvrRoamZones.Release(force);
        }

        [Test]
        public void WithNoKeepDataEveryPointIsPatrolled() =>
            Assert.That(AutonomousRvrRoamZones.IsPatrolPoint("test-rvr-none", eRealm.Albion, 1, 1, 1000, 1000), Is.True);

        [Test]
        public void WithNoKeepDataNoForceIsWithoutAPatrol() =>
            Assert.That(AutonomousRvrRoamZones.HasNoPatrol("no-data-force", eRealm.Albion, 0), Is.False);
    }
}
