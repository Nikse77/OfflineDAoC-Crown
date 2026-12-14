using System;
using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-14: against a long boss (GameEpicBoss) the healers spare their mana and, in a dragon raid, the casters and
    /// healers spread out around the boss on the army's side. In the 14:21 dragon raid healers emptied their mana in ~30 s.
    /// </summary>
    [TestFixture]
    public class UT_BossFightMode
    {
        [TestCase(false, 39, 1_000, 900, true)]          // outside a boss fight nothing changes
        [TestCase(true, 39, 100_000, 0, false)]          // in one: not above 25%
        [TestCase(true, 24, 100_000, 0, true)]           // below 25%, none before
        [TestCase(true, 24, 100_000, 90_000, false)]     // one 10 s ago
        [TestCase(true, 24, 100_000, 85_000, true)]      // one 15 s ago
        public void InstantHealsAreRareInABossFight(bool boss, int patient, long now, long last, bool expected) =>
            Assert.That(BossFightMode.InstantHealAllowed(boss, patient, now, last), Is.EqualTo(expected));

        [Test]
        public void TheArmyOutsideTheGroupIsHealedLaterInABossFight()
        {
            Assert.That(BossFightMode.OutsideGroupHealBelow(false), Is.EqualTo(80));
            Assert.That(BossFightMode.OutsideGroupHealBelow(true), Is.EqualTo(60));
        }

        [TestCase(false, 10, true, false)]
        [TestCase(true, 50, true, false)]
        [TestCase(true, 49, false, false)]
        [TestCase(true, 24, false, true)]
        public void TheManaReserveIsKept(bool boss, int mana, bool bigHeal, bool ownGroupOnly)
        {
            Assert.That(BossFightMode.BigHealAllowed(boss, mana), Is.EqualTo(bigHeal));
            Assert.That(BossFightMode.OwnGroupOnly(boss, mana), Is.EqualTo(ownGroupOnly));
        }

        [Test]
        public void ThePlacesAreOnTwoRowsOnTheArmysSideAndApart()
        {
            var toward = new Vector2(-1020, -1338); // Golestandt's home to the marker inside its lair
            var places = BossFightMode.PlaceOffsets(toward);
            double centre = Math.Atan2(toward.Y, toward.X);
            Assert.Multiple(() =>
            {
                Assert.That(places, Has.Count.GreaterThanOrEqualTo(40));
                foreach (Vector2 place in places)
                {
                    float distance = place.Length();
                    Assert.That(distance, Is.EqualTo(BossFightMode.InnerRowDistance).Within(1).Or.EqualTo(BossFightMode.OuterRowDistance).Within(1));
                    double off = Math.Abs(Math.IEEERemainder(Math.Atan2(place.Y, place.X) - centre, 2 * Math.PI));
                    Assert.That(off * 180 / Math.PI, Is.LessThanOrEqualTo(BossFightMode.ArcDegrees / 2 + 0.01));
                }
                for (int i = 0; i < places.Count; i++)
                    for (int j = i + 1; j < places.Count; j++)
                        Assert.That(Vector2.Distance(places[i], places[j]), Is.GreaterThanOrEqualTo(BossFightMode.PlaceSpacing - 1));
                // The first place is straight toward the army, on the inner row.
                Assert.That(Vector2.Distance(places[0], Vector2.Normalize(toward) * BossFightMode.InnerRowDistance), Is.LessThan(1));
            });
        }

        /// <summary>A place sees the boss from the height of the cast check: from 100 units 39 of 42 places were lost (19:35).</summary>
        [Test]
        public void APlaceSeesTheBossLikeACast() =>
            Assert.That(BossFightMode.PlaceSightHeight, Is.EqualTo(CombatLineOfSight.EyeHeight).And.EqualTo(48));

        [Test]
        public void NoDirectionGivesNoPlaces() => Assert.That(BossFightMode.PlaceOffsets(Vector2.Zero), Is.Empty);

        [TestCase(500, 0, true)]
        [TestCase(20, 1_000, false)]
        [TestCase(21, 1_000, true)]
        [TestCase(500, 20_000, false)]
        public void ABotWalksToItsPlaceAtMostTwentySeconds(float distance, long walking, bool expected) =>
            Assert.That(BossFightMode.PlaceStillToWalk(distance, walking), Is.EqualTo(expected));

        /// <summary>Owner 2026-12-14: bots the two rows cannot hold get places 40 units around the occupied ones, six directions;
        /// no minimum distance between extra places (some overlap is accepted).</summary>
        [Test]
        public void ExtraPlacesSitFortyUnitsAroundAnOccupiedPlace()
        {
            var offsets = BossFightMode.ExtraPlaceOffsets();
            Assert.Multiple(() =>
            {
                Assert.That(offsets, Has.Count.EqualTo(BossFightMode.ExtraPlaceDirections));
                Assert.That(BossFightMode.ExtraPlaceSpacing, Is.EqualTo(40));
                Assert.That(BossFightMode.PlaceArrivalRadius, Is.EqualTo(20));
                foreach (Vector2 offset in offsets)
                    Assert.That(offset.Length(), Is.EqualTo(BossFightMode.ExtraPlaceSpacing).Within(0.01));
                Assert.That(offsets.Distinct().Count(), Is.EqualTo(offsets.Count), "six distinct directions");
            });
        }
    }
}
