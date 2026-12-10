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

        private static eRealm OriginOf(string relic) => (eRealm)int.Parse(relic.Split(':')[1]);

        // Owner 2026-12-09: Hibernia's Lug's Spear on the Castle Excalibur pad beside Albion's Scabbard.
        [TestCase(eRealm.Hibernia, "spear:3")]  // recovery: the acting realm's own relic first
        [TestCase(eRealm.Midgard, "scabbard:1")] // no own relic there: the keep realm's own relic, as before
        [TestCase(eRealm.Albion, "scabbard:1")]  // the keep's own realm
        public void TheActingRealmsOwnRelicIsTheTargetFirst(eRealm acting, string expected) =>
            Assert.That(RelicRaid.RaidTargetOnPad(new[] { "scabbard:1", "spear:3" }, OriginOf, eRealm.Albion, acting), Is.EqualTo(expected));

        [Test]
        public void TheOwnRelicAloneStillTargetsTheKeepsRelicWhenNoneIsCaptured() =>
            Assert.That(RelicRaid.RaidTargetOnPad(new[] { "scabbard:1" }, OriginOf, eRealm.Albion, eRealm.Hibernia), Is.EqualTo("scabbard:1"));

        [Test]
        public void AStolenRelicIsATargetWhenThePadHasNoOwnRelic() =>
            Assert.That(RelicRaid.RaidTargetOnPad(new[] { "merlin:1" }, OriginOf, eRealm.Midgard, eRealm.Hibernia), Is.EqualTo("merlin:1"));

        [Test]
        public void ThePadsOwnRelicIsPreferredOverAStolenOne() =>
            Assert.That(RelicRaid.RaidTargetOnPad(new[] { "merlin:1", "horn:2" }, OriginOf, eRealm.Midgard, eRealm.Hibernia), Is.EqualTo("horn:2"));

        // Owner 2026-12-09: a realm may raid to recover its own relic. Owner 2026-12-10: an enemy relic is takeable from any enemy shrine.
        [TestCase(eRealm.Hibernia, true, eRealm.Albion, false, null)]                                  // recovery, even with its own not at home
        [TestCase(eRealm.Hibernia, true, eRealm.Hibernia, true, "This relic is already at home.")]
        [TestCase(eRealm.Hibernia, false, eRealm.None, false, "This relic is not on a shrine.")]       // carried or on the ground
        public void TheOwnRelicIsTakeableOnAnotherRealmsPad(eRealm original, bool mounted, eRealm padRealm, bool ownAtHome, string expected) =>
            Assert.That(RelicRaid.TakeableReason(eRealm.Hibernia, original, mounted, padRealm, eRelicType.Strength, ownAtHome), Is.EqualTo(expected));

        // Owner 2026-12-10: a relic stolen by another realm is still on an enemy shrine; a third realm may take it if its own same-type relic is at home.
        [TestCase(true, eRealm.Albion, true, null)]                                   // enemy relic on its own shrine, ours at home
        [TestCase(true, eRealm.Albion, false, "Your Strength relic is not at home.")] // the 22:17 refusal on the Scabbard
        [TestCase(true, eRealm.Midgard, true, null)]                                  // stolen relic on a third realm's shrine
        [TestCase(true, eRealm.Midgard, false, "Your Strength relic is not at home.")] // same, but our own is missing
        [TestCase(true, eRealm.Hibernia, true, "This relic is already at home.")]      // enemy relic on our own shrine
        [TestCase(true, eRealm.None, true, "This relic is not on a shrine.")]         // a mounted relic with no realm
        [TestCase(false, eRealm.None, true, "This relic is not on a shrine.")]        // carried or on the ground
        public void EnemyRelicsCanBeTakenFromAnyEnemyShrine(bool mounted, eRealm padRealm, bool ownAtHome, string expected) =>
            Assert.That(RelicRaid.TakeableReason(eRealm.Hibernia, eRealm.Albion, mounted, padRealm, eRelicType.Strength, ownAtHome), Is.EqualTo(expected));
    }
}
