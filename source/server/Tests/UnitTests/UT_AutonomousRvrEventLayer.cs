using System.Collections.Generic;
using DOL.Database;
using NUnit.Framework;

namespace DOL.GS.Tests;

[TestFixture, NonParallelizable]
public sealed class UT_AutonomousRvrEventLayer
{
    [SetUp] public void ResetEvents() => RvrEventTestState.Clear();
    [TearDown] public void ClearEvents() => RvrEventTestState.Clear();
    [Test]
    public void MajorAssaultWeightGrowsWithSizeAndLevel()
    {
        // Owner 2026-11-02: ChooseIntent was deleted with the priority menu; the weight and the join gate remain.
        Assert.That(AutonomousRvrEventLayer.MajorAssaultWeight(8, 50), Is.GreaterThan(AutonomousRvrEventLayer.MajorAssaultWeight(3, 30)));
    }

    [Test]
    public void MenuChoiceNeverCrossesAttackerAndDefenderRoles()
    {
        // Owner 2026-12-02: Defense must not become an assault just because the realm is the attacker in another event.
        Assert.That(AutonomousRvrEventLayer.ChoiceAllowsRole(AutonomousRvrEventLayer.Choice.Assault,
            eRealm.Hibernia, eRealm.Hibernia), Is.True);
        Assert.That(AutonomousRvrEventLayer.ChoiceAllowsRole(AutonomousRvrEventLayer.Choice.Assault,
            eRealm.Midgard, eRealm.Hibernia), Is.False);
        Assert.That(AutonomousRvrEventLayer.ChoiceAllowsRole(AutonomousRvrEventLayer.Choice.Defense,
            eRealm.Hibernia, eRealm.Hibernia), Is.False, "the attacker realm cannot be the defense choice");
        Assert.That(AutonomousRvrEventLayer.ChoiceAllowsRole(AutonomousRvrEventLayer.Choice.Defense,
            eRealm.Midgard, eRealm.Hibernia), Is.True, "the defender realm can join the defense");
        Assert.That(AutonomousRvrEventLayer.ChoiceAllowsRole(AutonomousRvrEventLayer.Choice.Defense,
            eRealm.Albion, eRealm.Hibernia), Is.True, "a third realm can join the defense");
    }

    [Test]
    public void SoloLowLevelAndUnsuppliedForcesCannotOpenKeepAssaults()
    {
        var solo = new AutonomousRvrEventLayer.Force("solo", eRealm.Albion, 1, 50, 0, true);
        var low = new AutonomousRvrEventLayer.Force("low", eRealm.Albion, 8, 34, 2, true);
        var unsupplied = new AutonomousRvrEventLayer.Force("poor", eRealm.Albion, 8, 50, 2, false);

        Assert.Multiple(() =>
        {
            // Owner 2026-11-02: ChooseIntent is gone; the same rule now gates the "open an assault" menu entry.
            Assert.That(AutonomousRvrEventLayer.MayOpenAssault(solo), Is.False, "one member cannot carry a siege");
            Assert.That(AutonomousRvrEventLayer.MayOpenAssault(low), Is.False, "below level 50");
            Assert.That(AutonomousRvrEventLayer.MayOpenAssault(unsupplied), Is.False, "no siege supplies");
            Assert.That(AutonomousRvrEventLayer.MayOpenAssault(new AutonomousRvrEventLayer.Force("fit", eRealm.Albion, 8, 50, 2)), Is.True);
        });
    }

    [Test]
    public void OpposingFrontierBotsAreEligibleOnlyWhenNormalServerCombatAllowsIt()
    {
        Assert.That(AutonomousRvrTargetPolicy.IsEligible(eRealm.Albion, eRealm.Midgard,
            true, true, true, false, true), Is.True);
        Assert.That(AutonomousRvrTargetPolicy.IsEligible(eRealm.Albion, eRealm.Albion,
            true, true, true, false, true), Is.False);
        Assert.That(AutonomousRvrTargetPolicy.IsEligible(eRealm.Albion, eRealm.Midgard,
            true, true, true, true, true), Is.False);
        Assert.That(AutonomousRvrTargetPolicy.IsEligible(eRealm.Albion, eRealm.Midgard,
            true, true, true, false, false), Is.False);
    }

    [Test]
    public void ForcedSiegeTakesTheArmyOfAnUnstartedAutomaticSiege()
    {
        // Run 7 (2026-10-14): a forced relic siege got no attackers; the realm's warbands were committed to an
        // automatic keep siege still mustering.
        AutonomousRvrEventLayer.StagedAssault = true;
        var keep = new AutonomousRvrEventLayer.LiveObjective("keep-auto", "Dun Crauchon", AutonomousRvrEventLayer.Intent.AssaultKeep,
            eRealm.Hibernia, 163, 100, 100, 0, false, 0, 0, 2, 2);
        var relic = new AutonomousRvrEventLayer.LiveObjective("relic-forced", "Dun Dagda", AutonomousRvrEventLayer.Intent.AssaultRelicKeep,
            eRealm.Hibernia, 163, 300, 300, 0, true, 0, 0, 2, 2);
        var force = new AutonomousRvrEventLayer.Force("a", eRealm.Midgard, 8, 50, 2);
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(force, new[] { keep }, 1, 0).TargetId, Is.EqualTo("keep-auto"));

        Assert.That(AutonomousRvrEventLayer.ForceStart(relic, eRealm.Midgard, 2, out _), Is.True);

        Assert.That(System.Linq.Enumerable.Select(AutonomousRvrEventLayer.Snapshot(), e => e.TargetId), Is.EquivalentTo(new[] { "relic-forced" }));
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(force, new[] { keep, relic }, 3, 0).TargetId, Is.EqualTo("relic-forced"));
    }

    [Test]
    public void MusteringArmyIsAnEventForceBeforeItsBattle()
    {
        // Run 8: group rendezvous held a mustering relic army because only a started battle exempted it.
        AutonomousRvrEventLayer.StagedAssault = true;
        var keep = new AutonomousRvrEventLayer.LiveObjective("keep-muster", "Dun Crauchon", AutonomousRvrEventLayer.Intent.AssaultKeep,
            eRealm.Hibernia, 163, 100, 100, 0, false, 0, 0, 2, 2);
        var force = new AutonomousRvrEventLayer.Force("m", eRealm.Midgard, 8, 50, 2);
        AutonomousRvrEventLayer.ChooseOrJoin(force, new[] { keep }, 1, 0);
        Assert.That(AutonomousRvrEventLayer.IsBattleForce("m", 2), Is.False);
        Assert.That(AutonomousRvrEventLayer.IsEventForce("m", 2), Is.True);
        Assert.That(AutonomousRvrEventLayer.IsEventForce("other", 2), Is.False);
    }

    [Test]
    public void OnlyTheAttackingForceIsAnAttacker()
    {
        // Owner 2026-11-25: defenders and the third realm follow their group leader like a patrol; only the force on the
        // attacker list keeps its own assault march. A force id reused by another realm never counts.
        AutonomousRvrEventLayer.StagedAssault = true;
        var keep = new AutonomousRvrEventLayer.LiveObjective("keep-role", "Test keep", AutonomousRvrEventLayer.Intent.AssaultKeep,
            eRealm.Hibernia, 163, 100, 100, 0, false, 0, 0, 2, 2);
        var attacker = new AutonomousRvrEventLayer.Force("att", eRealm.Midgard, 8, 50, 2);
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(attacker, new[] { keep }, 1, 0).TargetId, Is.EqualTo("keep-role"));

        Assert.Multiple(() =>
        {
            Assert.That(AutonomousRvrEventLayer.IsAttackingForce("att", eRealm.Midgard, 2), Is.True);
            Assert.That(AutonomousRvrEventLayer.IsAttackingForce("att", eRealm.Hibernia, 2), Is.False, "the realm is part of the role");
            Assert.That(AutonomousRvrEventLayer.IsAttackingForce("other", eRealm.Midgard, 2), Is.False);
        });
    }

    [Test]
    public void KeepAssaultIsSharedButParticipationIsCapped()
    {
        var keep = new AutonomousRvrEventLayer.LiveObjective("keep-1", "Dun Crauchon", AutonomousRvrEventLayer.Intent.AssaultKeep,
            eRealm.Hibernia, 163, 100, 100, 0, false, 0, 0, 2, 2);
        var first = new AutonomousRvrEventLayer.Force("a", eRealm.Albion, 8, 50, 2);
        var second = new AutonomousRvrEventLayer.Force("b", eRealm.Albion, 8, 50, 2);

        AutonomousRvrEventLayer.Plan opened = AutonomousRvrEventLayer.ChooseOrJoin(first, new[] { keep }, 1, 0);
        AutonomousRvrEventLayer.Plan joined = AutonomousRvrEventLayer.ChooseOrJoin(second, new[] { keep }, 2, 0);

        Assert.That(opened.IsSharedEvent, Is.True);
        Assert.That(joined.TargetId, Is.EqualTo("keep-1"));
    }

    [TestCase(49, 49)] [TestCase(50, 49)]
    public void UnderFiftyOrMixedLevelForceCannotJoinKeepOrRelicEvents(int average, int minimum)
    {
        var keep = new AutonomousRvrEventLayer.LiveObjective("keep-50", "Test keep", AutonomousRvrEventLayer.Intent.AssaultKeep,
            eRealm.Hibernia, 163, 100, 100, 0, false, 0, 0, 2, 2);
        var carrier = new AutonomousRvrEventLayer.LiveObjective("carrier-50", "Relic carrier", AutonomousRvrEventLayer.Intent.HuntEnemy,
            eRealm.Hibernia, 163, 100, 100, 0, false, 1, 0, 0, 0, true);
        var roam = new AutonomousRvrEventLayer.LiveObjective("roam-50", "Patrol", AutonomousRvrEventLayer.Intent.Roam,
            eRealm.Hibernia, 163, 200, 200, 0, false, 0, 0, 0, 0);
        var force = new AutonomousRvrEventLayer.Force("mixed-level", eRealm.Albion, 8, average, 2, MinimumMemberLevel: minimum);
        var plan = AutonomousRvrEventLayer.ChooseOrJoin(force, new[] { keep, carrier, roam }, 100, 0);
        Assert.That(plan.IsSharedEvent, Is.False);
        Assert.That(plan.TargetId, Is.EqualTo("roam-50"));
    }

    [Test]
    public void TheMenuNeverHandsAnEventToAForceThatCannotTakeOne()
    {
        var keep = new AutonomousRvrEventLayer.LiveObjective("keep-reserve", "Dun Bolg", AutonomousRvrEventLayer.Intent.AssaultKeep,
            eRealm.Hibernia, 163, 100, 100, 0, false, 0, 0, 2, 2);
        var roam = new AutonomousRvrEventLayer.LiveObjective("roam-reserve", "Bolg frontier", AutonomousRvrEventLayer.Intent.Roam,
            eRealm.Hibernia, 163, 200, 200, 0, false, 0, 0, 0, 0);
        var capable = new AutonomousRvrEventLayer.Force("reserve-capable", eRealm.Albion, 8, 50, 2);
        var decliner = new AutonomousRvrEventLayer.Force("reserve-decline", eRealm.Albion, 2, 20, 0);

        // Owner 2026-11-02: the leader picks one menu entry at random, so the capable force may open the assault or
        // patrol - never anything else - while a force that cannot carry a siege is never given an event at all.
        for (int i = 0; i < 12; i++)
        {
            AutonomousRvrEventLayer.Plan opened = AutonomousRvrEventLayer.ChooseOrJoin(
                capable with { GroupId = $"reserve-capable-{i}" }, [keep, roam], 100 + i, 0);
            Assert.That(opened, Is.Not.Null);
            Assert.That(opened.TargetId, Is.EqualTo("keep-reserve").Or.EqualTo("roam-reserve"));

            AutonomousRvrEventLayer.Plan declined = AutonomousRvrEventLayer.ChooseOrJoin(
                decliner with { GroupId = $"reserve-decline-{i}" }, [keep, roam], 200 + i, 1);
            Assert.That(declined, Is.Not.Null);
            Assert.That(declined.IsSharedEvent, Is.False);
            Assert.That(declined.TargetId, Is.EqualTo("roam-reserve"));
        }

        Assert.Multiple(() =>
        {
            Assert.That(AutonomousRvrEventLayer.ShouldJoinActiveEvent(capable, 8, AutonomousRvrEventLayer.OrdinaryAssaultCap, false, false, 0), Is.True);
            Assert.That(AutonomousRvrEventLayer.ShouldJoinActiveEvent(decliner, 16, AutonomousRvrEventLayer.OrdinaryAssaultCap, false, false, 1), Is.False);
        });
    }

    [Test]
    public void RelicChaseNeverTakesTheThiefRealmOrTheThirdRealm()
    {
        // Owner 2026-12-07 (C5c, b): a theft opens a hunt for the robbed realm only; no escort and no third realm.
        var carrier = new AutonomousRvrEventLayer.LiveObjective("carrier-1", "Strength relic carrier", AutonomousRvrEventLayer.Intent.HuntEnemy,
            eRealm.Hibernia, 163, 100, 100, 0, false, 1, 0, 0, 0, true);
        var thief = new AutonomousRvrEventLayer.Force("hib", eRealm.Hibernia, 6, 50, 1);
        var robbed = new AutonomousRvrEventLayer.Force("alb", eRealm.Albion, 6, 50, 1);
        var third = new AutonomousRvrEventLayer.Force("mid", eRealm.Midgard, 6, 50, 1);

        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(robbed, new[] { carrier }, 10, 0)?.TargetId, Is.Not.EqualTo("carrier-1"),
            "no hunt before a theft opens one");
        AutonomousRvrEventLayer.StartRelicChase(null, "carrier-1", eRealm.Albion, carrier, 10);

        // The robbed realm joining the hunt is covered by UT_PhysicalSiegeRally.RelicTheftEndsTheSiegeAndOnlyTheRobbedRealmHuntsTheThief.
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(thief, new[] { carrier }, 12, 0)?.TargetId, Is.Not.EqualTo("carrier-1"));
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(third, new[] { carrier }, 13, 0)?.TargetId, Is.Not.EqualTo("carrier-1"));
    }

    [Test]
    public void AuthoritativeZonePointEdgesRequireDistinctPersistedEndpoints()
    {
        Assert.That(AutonomousWorldBotController.IsAuthoritativeZonePointEdge(new DbZonePoint { SourceRegion = 163, TargetRegion = 161 }), Is.True);
        Assert.That(AutonomousWorldBotController.IsAuthoritativeZonePointEdge(new DbZonePoint { SourceRegion = 163, TargetRegion = 163 }), Is.False);
        Assert.That(AutonomousWorldBotController.IsAuthoritativeZonePointEdge(new DbZonePoint { SourceRegion = 0, TargetRegion = 161 }), Is.False);
    }
}
