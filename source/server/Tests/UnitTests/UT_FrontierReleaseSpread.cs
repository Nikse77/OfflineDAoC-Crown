using System;
using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_FrontierReleaseSpread
    {
        private static readonly (eRealm Realm, ushort Region)[] Gates =
        [
            (eRealm.Albion, 1), (eRealm.Albion, 100), (eRealm.Albion, 200),
            (eRealm.Midgard, 1), (eRealm.Midgard, 100), (eRealm.Midgard, 200),
            (eRealm.Hibernia, 1), (eRealm.Hibernia, 100), (eRealm.Hibernia, 200),
        ];

        [Test]
        public void EveryGateGivesEachBotAPlaceOfItsOwnInTheOpenGroundInFrontOfIt()
        {
            Assert.Multiple(() =>
            {
                foreach (var (realm, region) in Gates)
                {
                    Vector3[] offsets = Enumerable.Range(2700, 120).Select(id => AutonomousFrontierRelease.GateOffset(realm, region, id)).ToArray();
                    Assert.That(AutonomousFrontierRelease.TryGateFront(realm, region, out _), Is.True, $"{realm} {region}: a gate point exists");
                    Assert.That(offsets.Select(o => ((int)o.X / 20, (int)o.Y / 20)).Distinct().Count(), Is.GreaterThan(100),
                        $"{realm} {region}: 120 bots do not pile on a few places");
                    Assert.That(offsets.Max(o => o.Length()), Is.LessThanOrEqualTo(770), $"{realm} {region}: inside the 860 the waiting point allows");
                    Assert.That(offsets.Count(o => o == Vector3.Zero), Is.EqualTo(0), $"{realm} {region}: nobody on the gate coordinate");
                }
            });
        }

        [Test]
        public void TheSameBotAlwaysGetsTheSamePlace()
        {
            Assert.That(AutonomousFrontierRelease.GateOffset(eRealm.Albion, 1, 2711), Is.EqualTo(AutonomousFrontierRelease.GateOffset(eRealm.Albion, 1, 2711)));
        }
    }
}
