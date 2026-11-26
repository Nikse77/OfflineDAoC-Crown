using NUnit.Framework;

namespace DOL.GS.Tests
{
    /// <summary>
    /// Owner 2026-11-01: the patrol of an RvR force may be interrupted to defend one of the realm's own keeps, never to attack:
    /// an assault waits for the patrol to run out.
    /// </summary>
    [TestFixture, NonParallelizable]
    public sealed class UT_RvrPatrolInterrupts
    {
        [SetUp]
        public void Reset()
        {
            RvrEventTestState.Clear();
            AutonomousRvrEventLayer.SiegeScheduling = true;
            AutonomousRvrPatrolLock.Clear();
        }

        [TearDown]
        public void Clear()
        {
            RvrEventTestState.Clear();
            AutonomousRvrPatrolLock.Clear();
        }

        private static AutonomousRvrEventLayer.LiveObjective Keep(string id, eRealm owner, ushort region, bool underAttack = false) =>
            new(id, id, AutonomousRvrEventLayer.Intent.AssaultKeep, owner, region, 100, 100, 0, false, 0, 0, 0, 0,
                IsRelicCarrier: false, IsPortalKeep: false, UnderAttack: underAttack);

        [Test]
        public void APatrollingForceBreaksOffToDefendItsOwnKeep()
        {
            var midgardKeep = Keep("keep-midgard", eRealm.Midgard, 100, underAttack: true);
            Assert.That(AutonomousRvrEventLayer.ForceStart(midgardKeep, eRealm.Albion, 1_000, out string reason), Is.True, reason);

            var defenders = new AutonomousRvrEventLayer.Force("patrol-defenders", eRealm.Midgard, 8, 50, 2);
            const long tick = 1_000;
            Assert.That(AutonomousRvrPatrolLock.Holds(defenders.GroupId, tick), Is.True, "the force is on patrol");

            var plan = AutonomousRvrEventLayer.ChooseOrJoin(defenders, new[] { midgardKeep }, tick, 0);

            Assert.That(plan, Is.Not.Null);
            Assert.That(plan.Intent, Is.EqualTo(AutonomousRvrEventLayer.Intent.DefendEvent));
            Assert.That(plan.TargetId, Is.EqualTo("keep-midgard"));
            // The defense interrupted the patrol: the lock is released, and a fresh patrol starts when the defense is over.
            Assert.That(AutonomousRvrPatrolLock.Expired(defenders.GroupId, tick), Is.False, "released, not expired");
            Assert.That(AutonomousRvrPatrolLock.Holds(defenders.GroupId, tick + 120 * 60_000L), Is.True,
                "a new patrol starts after the defense");
        }

        [Test]
        public void APatrollingForceDoesNotBreakOffToAttack()
        {
            // A keep of Albion's own frontier held by Hibernia is a retake: it needs no conquest gap, so the patrol is the only
            // thing that can hold the force back.
            var lostKeep = Keep("keep-home", eRealm.Hibernia, 1);
            var attackers = new AutonomousRvrEventLayer.Force("patrol-attackers", eRealm.Albion, 8, 50, 2);
            const long tick = 1_000;
            Assert.That(AutonomousRvrPatrolLock.Holds(attackers.GroupId, tick), Is.True, "the force is on patrol");

            var plan = AutonomousRvrEventLayer.ChooseOrJoin(attackers, new[] { lostKeep }, tick, 0);

            Assert.That(plan?.Intent, Is.Not.EqualTo(AutonomousRvrEventLayer.Intent.AssaultKeep),
                "the patrol refuses an assault");
            Assert.That(AutonomousRvrEventLayer.Snapshot(), Is.Empty, "no siege was opened while the patrol holds");

            // The patrol over, the same force goes for the same keep.
            long over = tick + AutonomousRvrPatrolLock.MinimumMilliseconds;
            var later = AutonomousRvrEventLayer.ChooseOrJoin(attackers, new[] { lostKeep }, over, 0);

            Assert.That(later, Is.Not.Null);
            Assert.That(later.Intent, Is.EqualTo(AutonomousRvrEventLayer.Intent.AssaultKeep));
            Assert.That(later.TargetId, Is.EqualTo("keep-home"));
        }

        [Test]
        public void APatrollingForceBreaksOffToBringAnAssaultToItsMinimumArmy()
        {
            AutonomousRvrEventLayer.StagedAssault = true;   // the muster stage of production; the fixture clears it
            // Owner 2026-11-03: the patrol may be broken to defend or to reach the minimum number of attackers of an assault.
            var lostKeep = Keep("keep-home", eRealm.Hibernia, 1);
            var opener = new AutonomousRvrEventLayer.Force("opener", eRealm.Albion, 8, 50, 2);
            const long start = 1_000;
            Assert.That(AutonomousRvrPatrolLock.Holds(opener.GroupId, start), Is.True);
            long over = start + AutonomousRvrPatrolLock.MinimumMilliseconds;
            var opened = AutonomousRvrEventLayer.ChooseOrJoin(opener, new[] { lostKeep }, over, 0);
            Assert.That(opened?.Intent, Is.EqualTo(AutonomousRvrEventLayer.Intent.AssaultKeep));

            // A second force that began its patrol only now is still locked, yet the assault has 8 of its 16 and one group of two.
            var patroller = new AutonomousRvrEventLayer.Force("patroller", eRealm.Albion, 8, 50, 2);
            AutonomousRvrPatrolLock.Begin(patroller.GroupId, over);
            var joined = AutonomousRvrEventLayer.ChooseOrJoin(patroller, new[] { lostKeep }, over + 10, 0);

            Assert.That(joined, Is.Not.Null, "the patrol is broken to bring the assault to its minimum");
            Assert.That(joined.Intent, Is.EqualTo(AutonomousRvrEventLayer.Intent.AssaultKeep));
            Assert.That(joined.TargetId, Is.EqualTo("keep-home"));
            Assert.That(AutonomousRvrPatrolLock.Expired(patroller.GroupId, over + 10), Is.False, "released, not expired");
        }

        [Test]
        public void APatrollingForceStaysOnPatrolOnceTheAssaultHasItsMinimumArmy()
        {
            AutonomousRvrEventLayer.StagedAssault = true;   // the muster stage of production; the fixture clears it
            var lostKeep = Keep("keep-home", eRealm.Hibernia, 1);
            var opener = new AutonomousRvrEventLayer.Force("opener", eRealm.Albion, 8, 50, 2);
            const long start = 1_000;
            Assert.That(AutonomousRvrPatrolLock.Holds(opener.GroupId, start), Is.True);
            long over = start + AutonomousRvrPatrolLock.MinimumMilliseconds;
            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(opener, new[] { lostKeep }, over, 0)?.Intent,
                Is.EqualTo(AutonomousRvrEventLayer.Intent.AssaultKeep));
            var second = new AutonomousRvrEventLayer.Force("second", eRealm.Albion, 8, 50, 2);
            AutonomousRvrPatrolLock.Begin(second.GroupId, over);
            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(second, new[] { lostKeep }, over + 10, 0)?.Intent,
                Is.EqualTo(AutonomousRvrEventLayer.Intent.AssaultKeep), "the second group is needed: one group is not a coalition");

            // The assault now has two groups and 16 bots: a third force still inside its patrol is left alone.
            var third = new AutonomousRvrEventLayer.Force("third", eRealm.Albion, 8, 50, 2);
            AutonomousRvrPatrolLock.Begin(third.GroupId, over);
            var plan = AutonomousRvrEventLayer.ChooseOrJoin(third, new[] { lostKeep }, over + 30, 0);

            Assert.That(plan?.Intent, Is.Not.EqualTo(AutonomousRvrEventLayer.Intent.AssaultKeep));
        }

        [Test]
        public void ARealmOpensNoAssaultWithinTwentyMinutesOfAnotherRealmsOpening()
        {
            AutonomousRvrEventLayer.StagedAssault = true;
            // Owner 2026-11-10: the realms do not start together; the second opening waits twenty minutes after the first.
            const long minute = 60_000;
            var objectives = new[] { Keep("keep-home", eRealm.Hibernia, 1), Keep("keep-mid", eRealm.Albion, 100) };
            const long start = 1_000;
            long over = start + AutonomousRvrPatrolLock.MinimumMilliseconds;
            var albion = new AutonomousRvrEventLayer.Force("albion-open", eRealm.Albion, 8, 50, 2);
            var tooSoon = new AutonomousRvrEventLayer.Force("midgard-early", eRealm.Midgard, 8, 50, 2);
            var onTime = new AutonomousRvrEventLayer.Force("midgard-late", eRealm.Midgard, 8, 50, 2);
            foreach (var force in new[] { albion, tooSoon, onTime })
                Assert.That(AutonomousRvrPatrolLock.Holds(force.GroupId, start), Is.True);

            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(albion, objectives, over, 0)?.TargetId, Is.EqualTo("keep-home"));

            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(tooSoon, objectives, over + 19 * minute, 0)?.Intent,
                Is.Not.EqualTo(AutonomousRvrEventLayer.Intent.AssaultKeep), "nineteen minutes after the other realm's opening");
            var opened = AutonomousRvrEventLayer.ChooseOrJoin(onTime, objectives, over + 20 * minute, 0);
            Assert.That(opened?.Intent, Is.EqualTo(AutonomousRvrEventLayer.Intent.AssaultKeep));
            Assert.That(opened.TargetId, Is.EqualTo("keep-mid"));
        }

        [Test]
        public void AnOwnKeepRoamIsReachedAt250Not500()
        {
            var party = new AutonomousRvrEventLayer.Force("patrol-own-reach", eRealm.Albion, 8, 50, 2);
            var a = new AutonomousRvrEventLayer.LiveObjective("rvr-roam-a", "rvr-roam-a",
                AutonomousRvrEventLayer.Intent.Roam, eRealm.Albion, 1000, 10_000, 10_000, 0, false, 0, 0, 0, 0);
            var b = new AutonomousRvrEventLayer.LiveObjective("rvr-roam-b", "rvr-roam-b",
                AutonomousRvrEventLayer.Intent.Roam, eRealm.Albion, 1000, 90_000, 90_000, 0, false, 0, 0, 0, 0);
            const long start = 1_000;

            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(party, new[] { a }, start, 0)?.TargetId,
                Is.EqualTo("rvr-roam-a"));
            var threeHundred = new AutonomousRvrEventLayer.PatrolPosition(1000, 10_300, 10_000);
            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(party, new[] { b }, start + 60_000, 0, threeHundred)?.TargetId,
                Is.EqualTo("rvr-roam-a"), "300 units is outside the 250 own-keep radius");
            var twoHundred = new AutonomousRvrEventLayer.PatrolPosition(1000, 10_200, 10_000);
            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(party, new[] { b }, start + 61_000, 0, twoHundred)?.TargetId,
                Is.EqualTo("rvr-roam-b"), "200 units is inside the 250 own-keep radius");
        }

        [Test]
        public void AnAmbushPointIsHeldUntilTheSoloBotIsWithin300()
        {
            var solo = new AutonomousRvrEventLayer.Force("rvr-999", eRealm.Albion, 1, 50, 0,
                RoamingReserve: true, MemberIds: [999]);
            var a = Point("rvr-ambush-0-0", 10_000, 10_000);
            var b = Point("rvr-ambush-0-1", 90_000, 90_000);
            const long start = 1_000;

            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(solo, new[] { a }, start, 0)?.TargetId,
                Is.EqualTo("rvr-ambush-0-0"));
            var fiveHundred = new AutonomousRvrEventLayer.PatrolPosition(1000, 10_500, 10_000);
            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(solo, new[] { b }, start + 60_000, 0, fiveHundred)?.TargetId,
                Is.EqualTo("rvr-ambush-0-0"), "500 units is outside the 300-unit rectangle radius");
            var threeHundred = new AutonomousRvrEventLayer.PatrolPosition(1000, 10_300, 10_000);
            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(solo, new[] { b }, start + 61_000, 0, threeHundred)?.TargetId,
                Is.EqualTo("rvr-ambush-0-1"), "300 units is the rectangle's arrival radius");
        }

        private static AutonomousRvrEventLayer.LiveObjective Point(string id, int x, int y) =>
            new(id, id, AutonomousRvrEventLayer.Intent.Roam, eRealm.None, 1000, x, y, 0, false, 0, 0, 0, 0);

        [Test]
        public void APatrolKeepsItsPointUntilItIsReachedOrTwentyFiveMinutesPass()
        {
            // Owner 2026-11-03: the point of a patrol is held until the party reaches it, twenty-five minutes pass, or the patrol is
            // interrupted; it used to be drawn again at every review, about once a minute.
            var party = new AutonomousRvrEventLayer.Force("patrol-hold", eRealm.Albion, 8, 50, 2);
            var a = Point("rvr-roam-a", 10_000, 10_000);
            var b = Point("rvr-roam-b", 90_000, 90_000);
            const long start = 1_000;

            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(party, new[] { a }, start, 0)?.TargetId, Is.EqualTo("rvr-roam-a"));
            var far = new AutonomousRvrEventLayer.PatrolPosition(1000, 50_000, 50_000);

            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(party, new[] { b }, start + 60_000, 0, far)?.TargetId,
                Is.EqualTo("rvr-roam-a"), "a minute later, not there yet: the same point");
            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(party, new[] { b }, start + 24 * 60_000 + 59_000, 0, far)?.TargetId,
                Is.EqualTo("rvr-roam-a"), "just under twenty-five minutes: still the same point");
            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(party, new[] { b }, start + 25 * 60_000, 0, far)?.TargetId,
                Is.EqualTo("rvr-roam-b"), "twenty-five minutes: a new point");
        }

        [Test]
        public void APatrolChoosesANewPointOnceThePartyHasReachedIt()
        {
            var party = new AutonomousRvrEventLayer.Force("patrol-reached", eRealm.Albion, 8, 50, 2);
            var a = Point("rvr-roam-a", 10_000, 10_000);
            var b = Point("rvr-roam-b", 90_000, 90_000);
            const long start = 1_000;

            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(party, new[] { a }, start, 0)?.TargetId, Is.EqualTo("rvr-roam-a"));
            var there = new AutonomousRvrEventLayer.PatrolPosition(1000, 10_400, 10_300);

            Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(party, new[] { b }, start + 60_000, 0, there)?.TargetId,
                Is.EqualTo("rvr-roam-b"), "the party is at the point: it may pick another");
        }
    }
}
