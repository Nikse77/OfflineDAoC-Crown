using System;
using System.Linq;
using System.Reflection;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-10-31, step 4 of the RvR plan: retake first, then conquest of a normal keep in one of the other two frontiers.
    /// Owner 2026-11-29: the enemy frontiers alternate; the keeps are weighted by distance (25/21/18/14/11/7/4, renormalised
    /// when fewer than seven are available); relic keeps are never automatic targets.
    /// </summary>
    [TestFixture]
    public class UT_RvrCampaign
    {
        private const long Minute = 60_000;

        [SetUp]
        public void ResetCampaignState()
        {
            foreach (string name in new[] { "LastConquest", "Gap", "LastConquestRegion" })
            {
                object value = typeof(AutonomousRvrCampaign).GetField(name, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                value.GetType().GetMethod("Clear").Invoke(value, null);
            }
        }

        private static AutonomousRvrEventLayer.LiveObjective Keep(string id, ushort region, int x, int y,
            eRealm owner = eRealm.Midgard, bool relic = false) =>
            new(id, id, AutonomousRvrEventLayer.Intent.AssaultKeep, owner, region, x, y, 0, relic, 0, 0, 0, 0);

        /// <summary>A Random that always returns the same value for the weighted draw.</summary>
        private sealed class FixedRandom : Random
        {
            private readonly int _value;
            public FixedRandom(int value) => _value = value;
            public override int Next(int maxValue) => maxValue <= 0 ? 0 : Math.Clamp(_value, 0, maxValue - 1);
        }

        [TestCase(null, 0L, true)]
        [TestCase(0L, 39 * Minute, false)]
        [TestCase(0L, 40 * Minute - 1, false)]
        [TestCase(0L, 40 * Minute, true)]
        [TestCase(1_000L, 41 * Minute, true)]
        public void TheDefaultConquestGapIsFortyMinutesFromTheEndOfTheAttempt(long? last, long now, bool expected) =>
            Assert.That(AutonomousRvrCampaign.ConquestGapElapsed(last, now), Is.EqualTo(expected));

        [Test]
        public void EachAttemptDrawsTheNextGapBetweenThirtyAndSixtyMinutes()
        {
            try
            {
                AutonomousRvrCampaign.Roll = () => 0d;
                AutonomousRvrCampaign.RecordConquest(eRealm.Albion, 0);
                Assert.That(AutonomousRvrCampaign.GapFor(eRealm.Albion), Is.EqualTo(30 * Minute));
                AutonomousRvrCampaign.Roll = () => 0.5;
                AutonomousRvrCampaign.RecordConquest(eRealm.Hibernia, 0);
                Assert.That(AutonomousRvrCampaign.GapFor(eRealm.Hibernia), Is.EqualTo(45 * Minute));
                Assert.That(AutonomousRvrCampaign.GapFor(eRealm.Albion), Is.EqualTo(30 * Minute), "each realm keeps its own draw");
                Assert.That(AutonomousRvrCampaign.ConquestGapElapsed(0, 30 * Minute - 1, AutonomousRvrCampaign.GapFor(eRealm.Albion)), Is.False);
                Assert.That(AutonomousRvrCampaign.ConquestGapElapsed(0, 30 * Minute, AutonomousRvrCampaign.GapFor(eRealm.Albion)), Is.True);
            }
            finally { AutonomousRvrCampaign.Roll = () => Random.Shared.NextDouble(); }
        }

        [Test]
        public void TheHomeFrontiersAreAlbion1Midgard100Hibernia200()
        {
            Assert.That(AutonomousRvrCampaign.HomeRegion(eRealm.Albion), Is.EqualTo((ushort)1));
            Assert.That(AutonomousRvrCampaign.HomeRegion(eRealm.Midgard), Is.EqualTo((ushort)100));
            Assert.That(AutonomousRvrCampaign.HomeRegion(eRealm.Hibernia), Is.EqualTo((ushort)200));
        }

        [Test]
        public void AKeepOfTheOwnFrontierHeldByAnotherRealmIsRetakenFirst()
        {
            var assaultable = new[] { Keep("home-keep", 1, 10, 10, eRealm.Hibernia), Keep("far-keep", 100, 10, 10) };

            var chosen = AutonomousRvrCampaign.SelectAssault(eRealm.Albion, assaultable, homeLost: true, null, 0, _ => null, new Random(1), out bool conquest);

            Assert.That(chosen.Id, Is.EqualTo("home-keep"));
            Assert.That(conquest, Is.False);
        }

        [Test]
        public void TheRetakeOfTheOwnFrontierWaitsForTheGapToo()
        {
            var assaultable = new[] { Keep("home-keep", 1, 10, 10, eRealm.Hibernia) };
            try
            {
                AutonomousRvrCampaign.Roll = () => 0d;
                AutonomousRvrCampaign.RecordConquest(eRealm.Albion, 0);
            }
            finally { AutonomousRvrCampaign.Roll = () => Random.Shared.NextDouble(); }

            long gap = AutonomousRvrCampaign.GapFor(eRealm.Albion);
            Assert.That(gap, Is.EqualTo(30 * Minute));
            Assert.That(AutonomousRvrCampaign.SelectAssault(eRealm.Albion, assaultable, true, 0, gap - 1, _ => null, new Random(1), out _), Is.Null);
            Assert.That(AutonomousRvrCampaign.SelectAssault(eRealm.Albion, assaultable, true, 0, gap, _ => null, new Random(1), out bool conquest).Id,
                Is.EqualTo("home-keep"));
            Assert.That(conquest, Is.False);
        }

        [Test]
        public void WhileAKeepOfTheOwnFrontierIsLostThereIsNoConquest()
        {
            // the lost keep is already under siege or on cooldown, so it is not assaultable now; the other frontiers must wait
            var assaultable = new[] { Keep("far-keep", 100, 10, 10) };

            var chosen = AutonomousRvrCampaign.SelectAssault(eRealm.Albion, assaultable, homeLost: true, null, 0, _ => null, new Random(1), out bool conquest);

            Assert.That(chosen, Is.Null);
            Assert.That(conquest, Is.False);
        }

        [Test]
        public void TheConquestWaitsForTheGapAndThenPicksByDistance()
        {
            var assaultable = new[] { Keep("far", 100, 900, 900), Keep("near", 100, 110, 100), Keep("middle", 100, 400, 400) };
            Func<ushort, (int X, int Y)?> entry = region => region == 100 ? (100, 100) : null;

            AutonomousRvrCampaign.Roll = () => 1d;
            AutonomousRvrCampaign.RecordConquest(eRealm.Albion, 0);
            AutonomousRvrCampaign.Roll = () => Random.Shared.NextDouble();
            long gap = AutonomousRvrCampaign.GapFor(eRealm.Albion);
            Assert.That(gap, Is.EqualTo(60 * Minute));
            var tooSoon = AutonomousRvrCampaign.SelectAssault(eRealm.Albion, assaultable, false, 0, gap - 1, entry, new Random(1), out bool early);
            var later = AutonomousRvrCampaign.SelectAssault(eRealm.Albion, assaultable, false, 0, gap, entry, new FixedRandom(0), out bool conquest);

            Assert.That(tooSoon, Is.Null);
            Assert.That(early, Is.False);
            Assert.That(later.Id, Is.EqualTo("near"));
            Assert.That(conquest, Is.True);
        }

        [Test]
        public void TheEnemyFrontiersAlternate()
        {
            var assaultable = new[] { Keep("midgard-keep", 100, 10, 10), Keep("hibernia-keep", 200, 10, 10) };

            var fromMidgard = AutonomousRvrCampaign.SelectAssault(eRealm.Albion, assaultable, false, null, 0,
                _ => (0, 0), new FixedRandom(0), out bool conquest, lastConquestRegion: (ushort)100);
            var fromHibernia = AutonomousRvrCampaign.SelectAssault(eRealm.Albion, assaultable, false, null, 0,
                _ => (0, 0), new FixedRandom(0), out _, lastConquestRegion: (ushort)200);

            Assert.That(fromMidgard.Id, Is.EqualTo("hibernia-keep"));
            Assert.That(fromHibernia.Id, Is.EqualTo("midgard-keep"));
            Assert.That(conquest, Is.True);
        }

        [Test]
        public void AFrontierWithoutTargetsFallsBackToTheOther()
        {
            var onlyMidgard = new[] { Keep("midgard-keep", 100, 10, 10) };
            var onlyHibernia = new[] { Keep("hibernia-keep", 200, 10, 10) };

            var fallbackToMidgard = AutonomousRvrCampaign.SelectAssault(eRealm.Albion, onlyMidgard, false, null, 0,
                _ => (0, 0), new FixedRandom(0), out _, lastConquestRegion: (ushort)200);
            var fallbackToHibernia = AutonomousRvrCampaign.SelectAssault(eRealm.Albion, onlyHibernia, false, null, 0,
                _ => (0, 0), new FixedRandom(0), out _, lastConquestRegion: (ushort)100);

            Assert.That(fallbackToMidgard.Id, Is.EqualTo("midgard-keep"));
            Assert.That(fallbackToHibernia.Id, Is.EqualTo("hibernia-keep"));
        }

        [Test]
        public void TheConquestPicksOneOfTheOtherTwoFrontiersAtRandomAndNeverTheOwn()
        {
            var assaultable = new[] { Keep("midgard-keep", 100, 10, 10), Keep("hibernia-keep", 200, 10, 10) };
            var regions = Enumerable.Range(0, 60).Select(seed =>
                AutonomousRvrCampaign.SelectAssault(eRealm.Albion, assaultable, false, null, 0, _ => null, new Random(seed), out _).RegionId).ToArray();

            Assert.That(regions.Distinct(), Is.EquivalentTo(new ushort[] { 100, 200 }), "both frontiers are chosen over many tries");
            Assert.That(regions, Has.None.EqualTo((ushort)1));
        }

        [Test]
        public void RelicKeepsAreNeverAutomaticTargets()
        {
            var relic = Keep("relic", 100, 0, 0, relic: true);
            var normal = Keep("normal", 100, 100, 100);

            var chosen = AutonomousRvrCampaign.SelectAssault(eRealm.Albion, new[] { relic, normal }, false, null, 0,
                _ => (0, 0), new FixedRandom(0), out bool conquest, lastConquestRegion: (ushort)100);

            Assert.That(chosen.Id, Is.EqualTo("normal"));
            Assert.That(conquest, Is.True);
        }

        [Test]
        public void RelicHomeKeepsAreIgnoredByRetake()
        {
            var relic = Keep("home-relic", 1, 10, 10, eRealm.Hibernia, relic: true);

            var chosen = AutonomousRvrCampaign.SelectAssault(eRealm.Albion, new[] { relic }, homeLost: true, null, 0,
                _ => (0, 0), new FixedRandom(0), out bool conquest);

            Assert.That(chosen, Is.Null);
            Assert.That(conquest, Is.False);
        }

        [Test]
        public void DistanceWeightsForSevenKeepsAreTheTable()
        {
            int[] weights = AutonomousRvrCampaign.DistanceWeightsFor(7);
            Assert.That(weights, Is.EqualTo(new[] { 25, 21, 18, 14, 11, 7, 4 }));
            Assert.That(weights.Sum(), Is.EqualTo(100));
        }

        [Test]
        public void DistanceWeightsForFewerKeepsStillTotalOneHundred()
        {
            Assert.That(AutonomousRvrCampaign.DistanceWeightsFor(6), Is.EqualTo(new[] { 26, 22, 19, 15, 11, 7 }));
            Assert.That(AutonomousRvrCampaign.DistanceWeightsFor(5), Is.EqualTo(new[] { 28, 24, 20, 16, 12 }));
            Assert.That(AutonomousRvrCampaign.DistanceWeightsFor(4), Is.EqualTo(new[] { 32, 27, 23, 18 }));
            Assert.That(AutonomousRvrCampaign.DistanceWeightsFor(3), Is.EqualTo(new[] { 39, 33, 28 }));
            Assert.That(AutonomousRvrCampaign.DistanceWeightsFor(2), Is.EqualTo(new[] { 54, 46 }));
            Assert.That(AutonomousRvrCampaign.DistanceWeightsFor(1), Is.EqualTo(new[] { 100 }));
            Assert.That(AutonomousRvrCampaign.DistanceWeightsFor(0), Is.Empty);

            for (int count = 1; count <= 7; count++)
                Assert.That(AutonomousRvrCampaign.DistanceWeightsFor(count).Sum(), Is.EqualTo(100), $"count {count}");
        }

        [Test]
        public void TheWeightedChoiceFollowsTheDistanceOrder()
        {
            var assaultable = Enumerable.Range(0, 7)
                .Select(index => Keep($"keep-{index}", 100, index * 10, 0))
                .ToArray();

            string Chosen(int roll) => AutonomousRvrCampaign.SelectAssault(eRealm.Albion, assaultable, false, null, 0,
                _ => (0, 0), new FixedRandom(roll), out _, lastConquestRegion: (ushort)100).Id;

            Assert.That(Chosen(0), Is.EqualTo("keep-0"));
            Assert.That(Chosen(24), Is.EqualTo("keep-0"));
            Assert.That(Chosen(25), Is.EqualTo("keep-1"));
            Assert.That(Chosen(45), Is.EqualTo("keep-1"));
            Assert.That(Chosen(46), Is.EqualTo("keep-2"));
            Assert.That(Chosen(63), Is.EqualTo("keep-2"));
            Assert.That(Chosen(64), Is.EqualTo("keep-3"));
            Assert.That(Chosen(77), Is.EqualTo("keep-3"));
            Assert.That(Chosen(78), Is.EqualTo("keep-4"));
            Assert.That(Chosen(88), Is.EqualTo("keep-4"));
            Assert.That(Chosen(89), Is.EqualTo("keep-5"));
            Assert.That(Chosen(95), Is.EqualTo("keep-5"));
            Assert.That(Chosen(96), Is.EqualTo("keep-6"));
            Assert.That(Chosen(99), Is.EqualTo("keep-6"));
        }

        [Test]
        public void NothingToAssaultGivesNothing()
        {
            Assert.That(AutonomousRvrCampaign.SelectAssault(eRealm.Albion, Array.Empty<AutonomousRvrEventLayer.LiveObjective>(), false, null, 0,
                _ => null, new Random(1), out bool conquest), Is.Null);
            Assert.That(conquest, Is.False);
        }

        [Test]
        public void TheRealmRemembersItsLastConquestAttempt()
        {
            Assert.That(AutonomousRvrCampaign.LastConquestTick(eRealm.Midgard), Is.Null.Or.TypeOf<long>());
            Assert.That(AutonomousRvrCampaign.LastConquestRegionOf(eRealm.Midgard), Is.Null);
            AutonomousRvrCampaign.RecordConquest(eRealm.Midgard, 12_345, 100);
            Assert.That(AutonomousRvrCampaign.LastConquestTick(eRealm.Midgard), Is.EqualTo(12_345L));
            Assert.That(AutonomousRvrCampaign.LastConquestRegionOf(eRealm.Midgard), Is.EqualTo((ushort)100));
            AutonomousRvrCampaign.RecordConquest(eRealm.Midgard, 20_000, null);
            Assert.That(AutonomousRvrCampaign.LastConquestRegionOf(eRealm.Midgard), Is.EqualTo((ushort)100), "a retake does not change the alternation");
        }
    }
}
