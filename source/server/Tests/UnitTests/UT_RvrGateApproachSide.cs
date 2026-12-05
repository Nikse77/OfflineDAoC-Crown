using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_RvrGateApproachSide
    {
        private sealed class Mesh : PathfindingMgrBase
        {
            public override bool IsAvailable => true;
            public override bool HasNavmesh(Zone zone) => true;
            public override bool HasLineOfSight(Zone zone, Vector3 from, Vector3 to, EDtPolyFlags[] filters) => true;
            public override Vector3? GetClosestPoint(Zone zone, Vector3 point, float x, float y, float z,
                EDtPolyFlags[] filters) => point;
            public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end,
                EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes)
            {
                nodes[0] = new(end, EDtPolyFlags.Walk);
                return new(PathfindingStatus.PathFound, 1);
            }
        }

        private static Region FlatRegion()
        {
            var region = (Region)RuntimeHelpers.GetUninitializedObject(typeof(Region));
            typeof(Region).GetField("m_regionData", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(region, new RegionData { Id = 1 });
            var zones = new List<Zone>();
            typeof(Region).GetField("m_zones", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(region, zones);
            zones.Add(new Zone(region, 15, "test", -100000, -100000, 200000, 200000,
                15, false, 0, false, 0, 0, 0, 0, 0));
            return region;
        }

        [Test]
        public void InnerDoorApproachStaysOnTheOuterGateSideAtSursbrooke()
        {
            var gate = new Vector3(582022, 365431, 6042);
            var approachFrom = new Vector2(582670, 366981);
            AssertApproach(gate, approachFrom, new Vector3(582199, 365639, 6043), new Vector3(582364, 365512, 5848));
        }

        [Test]
        public void InnerDoorApproachStaysOnTheOuterGateSideAtBenowyc()
        {
            var gate = new Vector3(653401, 345539, 6474);
            var approachFrom = new Vector2(652009, 346442);
            AssertApproach(gate, approachFrom, new Vector3(653350, 345794, 6474), new Vector3(653430, 345890, 6280));
        }

        private static void AssertApproach(Vector3 gate, Vector2 approachFrom, Vector3 actor, Vector3 center)
        {
            bool found = AutonomousRvrApproach.TryGateApproach(new Mesh(), FlatRegion(), eRealm.Midgard,
                actor, center, new[] { gate }, out Vector3 point, 0, _ => approachFrom);

            Assert.That(found, Is.True);
            Vector2 offset = new(point.X - gate.X, point.Y - gate.Y);
            Assert.That(Vector2.Dot(offset, approachFrom - new Vector2(gate.X, gate.Y)), Is.GreaterThan(0f),
                "the approach must lie on the outer-gate side of the inner door");
            Assert.That(Vector2.Distance(new(point.X, point.Y), new(gate.X, gate.Y)),
                Is.InRange(400f, 900f));
        }
    }
}
