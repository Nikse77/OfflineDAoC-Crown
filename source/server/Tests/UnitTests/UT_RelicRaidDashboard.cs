using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-07 (relic raid, C8): the raid's own defender and third-realm caps; the relic a dashboard test raid takes.</summary>
    [TestFixture]
    public class UT_RelicRaidDashboard
    {
        [TestCase(true, 32, 0, 32)]
        [TestCase(false, 32, 0, 0)]    // the third realm stays out
        [TestCase(false, 32, 16, 16)]
        [TestCase(true, -5, 0, 0)]
        public void TheRaidTakesItsOwnCaps(bool defender, int defenders, int third, int expected) =>
            Assert.That(AutonomousRvrEventLayer.RaidRealmCap(defender, defenders, third), Is.EqualTo(expected));

        [Test]
        public void TheKeepRealmsOwnRelicIsTheTarget()
        {
            var mounted = new[] { ("captured", eRealm.Albion), ("own", eRealm.Hibernia) };
            Assert.That(RelicRaid.OwnRelic(mounted.Select(m => m.Item1 + ":" + (int)m.Item2), r => (eRealm)int.Parse(r.Split(':')[1]), eRealm.Hibernia),
                Is.EqualTo("own:3"));
        }

        [Test]
        public void NoOwnRelicNoTarget() =>
            Assert.That(RelicRaid.OwnRelic(new[] { "captured:1" }, r => (eRealm)int.Parse(r.Split(':')[1]), eRealm.Hibernia), Is.Null);
    }
}
