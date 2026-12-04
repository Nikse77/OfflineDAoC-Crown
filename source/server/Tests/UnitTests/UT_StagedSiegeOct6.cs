using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using DOL.GS;
using NUnit.Framework;

namespace DOL.GS.Tests;

/// <summary>Keep sieges gather at the siege camp and assault together (rvr_siege_staged_assault).</summary>
[TestFixture, NonParallelizable]
public class UT_StagedSiegeOct6
{
    [SetUp] public void SetUp() { RvrEventTestState.Clear(); AutonomousRvrEventLayer.StagedAssault = true; }
    [TearDown] public void TearDown() => RvrEventTestState.Clear();

    [Test]
    public void AnAutomaticSiegeRalliesFirstInsteadOfStartingTheBattle()
    {
        string id = Guid.NewGuid().ToString();
        long opened = GameLoop.GameLoopTime;
        var objective = new AutonomousRvrEventLayer.LiveObjective(id, "Staged keep",
            AutonomousRvrEventLayer.Intent.AssaultKeep, eRealm.Hibernia, 200, 100, 100, 0, false, 0, 0, 5, 2);
        var attacker = new AutonomousRvrEventLayer.Force(id + "-attack", eRealm.Albion, 8, 50, 1);

        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(attacker, [objective], opened, 0)?.TargetId, Is.EqualTo(id));
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousRvrEventLayer.IsBattleForce(attacker.GroupId, opened), Is.False, "no battle before the army gathers");
            Assert.That(AutonomousRvrEventLayer.IsRallying(attacker.GroupId, opened), Is.True);
            Assert.That(AutonomousRvrEventLayer.GetRallyOrder(attacker.GroupId, eRealm.Albion, opened)?.Slots.Length, Is.EqualTo(8));
            Assert.That(AutonomousRvrEventLayer.Snapshot().Single(b => b.TargetId == id).Kind, Is.EqualTo("Keep siege rally"));
        });
    }

    /// <summary>Owner 2026-11-10: a thin keep muster is extended up to three times (12, 6 and 6 minutes); this steps through them and returns the moment after the last.</summary>
    private static long AfterTheExtensions(string groupId, long firstDeadline)
    {
        long moment = firstDeadline;
        foreach (long extension in AutonomousRvrEventLayer.MusterExtensionsMilliseconds)
        {
            AutonomousRvrEventLayer.GetRallyOrder(groupId, eRealm.Albion, moment);
            moment += extension + 1;
        }
        return moment;
    }

    [Test]
    public void ARetakeAfterAPlayersCaptureMustersFiveMinutesPlusFiveExtensionsOfFive()
    {
        // Owner 2026-11-10: 5+5+5+5+5+5. The realm that lost a keep to a player waits for its army up to thirty minutes, then marches with who is there.
        const long minute = 60_000;
        const long start = 5_000_000;
        string id = Guid.NewGuid().ToString();
        var layer = typeof(AutonomousRvrEventLayer);
        Type type = layer.GetNestedType("ActiveEvent", BindingFlags.NonPublic);
        object lost = Activator.CreateInstance(type, true);
        void Set(object target, string field, object value) => type.GetField(field).SetValue(target, value);
        object Get(object target, string field) => type.GetField(field).GetValue(target);
        Set(lost, "TargetId", id);
        Set(lost, "Target", new AutonomousRvrEventLayer.LiveObjective(id, "Retake keep", AutonomousRvrEventLayer.Intent.AssaultKeep,
            eRealm.Albion, 100, 100, 100, 0, false, 0, 0, 2, 2));
        Set(lost, "AttackerRealm", eRealm.Albion);
        Set(lost, "DefenderRealm", eRealm.Midgard);
        Set(lost, "RelicKeep", false);
        Set(lost, "ExpiresTick", start + 1_000 * minute);
        Set(lost, "DefenseReaction", true);
        var events = (IDictionary)layer.GetField("Events", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        events[id] = lost;

        AutonomousRvrEventLayer.EndTarget(id, start, eRealm.Albion);   // a player took the keep: Midgard retakes it
        object retake = events[id];
        Assert.That((bool)Get(retake, "Retake"), Is.True);
        Assert.That((long)Get(retake, "MusterDeadlineTick"), Is.EqualTo(start + 5 * minute));
        for (int extension = 1; extension <= 5; extension++)
        {
            long moment = (long)Get(retake, "MusterDeadlineTick") + 1;
            AutonomousRvrEventLayer.GetRallyOrder("nobody", eRealm.Midgard, moment);
            Assert.That((int)Get(retake, "MusterExtensions"), Is.EqualTo(extension));
            Assert.That((long)Get(retake, "MusterDeadlineTick"), Is.EqualTo(moment + 5 * minute));
            Assert.That((bool)Get(retake, "Marching"), Is.False, "still mustering");
        }
        AutonomousRvrEventLayer.GetRallyOrder("nobody", eRealm.Midgard, (long)Get(retake, "MusterDeadlineTick") + 1);
        Assert.That((int)Get(retake, "MusterExtensions"), Is.EqualTo(5), "no sixth extension");
        Assert.That((bool)Get(retake, "Marching"), Is.True, "after the fifth extension the retake marches with who is there");
    }

    [Test]
    public void AKeepMusterIsTwelveMinutesPlusExtensionsOfTwelveSixAndSix()
    {
        Assert.That(AutonomousRvrEventLayer.HomeMusterMilliseconds, Is.EqualTo(12 * 60_000L));
        Assert.That(AutonomousRvrEventLayer.MusterExtensionsMilliseconds, Is.EqualTo(new[] { 12 * 60_000L, 6 * 60_000L, 6 * 60_000L }));
        Assert.That(AutonomousRvrEventLayer.MusterExtensionMilliseconds, Is.EqualTo(12 * 60_000L));
    }

    [Test]
    public void AttackersMusterAtHomeFirstAndMarchAtTheMusterDeadline()
    {
        string id = Guid.NewGuid().ToString();
        long opened = GameLoop.GameLoopTime;
        var objective = new AutonomousRvrEventLayer.LiveObjective(id, "Muster keep",
            AutonomousRvrEventLayer.Intent.AssaultKeep, eRealm.Hibernia, 200, 100, 100, 0, false, 0, 0, 5, 2);
        var attacker = new AutonomousRvrEventLayer.Force(id + "-attack", eRealm.Albion, 8, 50, 1);
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(attacker, [objective], opened, 0)?.TargetId, Is.EqualTo(id));

        Assert.That(AutonomousRvrEventLayer.GetRallyOrder(attacker.GroupId, eRealm.Albion, opened)?.HomeMuster, Is.True,
            "attackers gather at their border keep first");
        long firstDeadline = opened + AutonomousRvrEventLayer.HomeMusterMilliseconds + 1;
        Assert.That(AutonomousRvrEventLayer.GetRallyOrder(attacker.GroupId, eRealm.Albion, firstDeadline)?.HomeMuster, Is.True,
            "a muster too thin to start a battle waits once more for the army on its way");
        long marched = AfterTheExtensions(attacker.GroupId, firstDeadline);
        // Owner 2026-11-01 (sixteen), 2026-11-03 (twenty): nobody mustered, so under the minimum an army needs the rally fails instead of marching.
        Assert.That(AutonomousRvrEventLayer.GetRallyOrder(attacker.GroupId, eRealm.Albion, marched), Is.Null,
            "a rally with fewer than 20 attackers at its extended deadline fails");
    }

    [Test]
    public void TwoGroupsWithoutTheirLeadersDoNotMarchAtTheExtendedMusterDeadline()
    {
        string id = Guid.NewGuid().ToString();
        long opened = GameLoop.GameLoopTime;
        var objective = new AutonomousRvrEventLayer.LiveObjective(id, "Muster keep",
            AutonomousRvrEventLayer.Intent.AssaultKeep, eRealm.Hibernia, 200, 100, 100, 0, false, 0, 0, 5, 2);
        var attacker = new AutonomousRvrEventLayer.Force(id + "-attack", eRealm.Albion, 8, 50, 1);
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(attacker, [objective], opened, 0)?.TargetId, Is.EqualTo(id));
        var second = new AutonomousRvrEventLayer.Force(id + "-second", eRealm.Albion, 8, 50, 1);
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(second, [objective], opened, 0)?.TargetId, Is.EqualTo(id));
        // Owner 2026-12-05: the march needs the leader of every assigned group at the border
        // keep, not just a member count. Anonymous attendance therefore no longer marches;
        // the pure group-level gate is pinned in UT_RvrArmyAndLogin.
        for (int member = 1; member <= AutonomousRvrEventLayer.MinimumArmy; member++)
            AutonomousRvrEventLayer.ReportMusterAttendance(id, member % 2 == 0 ? attacker.GroupId : second.GroupId,
                9000 + member, true, opened, null, default);
        long firstDeadline = opened + AutonomousRvrEventLayer.HomeMusterMilliseconds + 1;
        AutonomousRvrEventLayer.GetRallyOrder(attacker.GroupId, eRealm.Albion, firstDeadline);   // the thin muster is extended (12, 6 and 6 minutes: owner 2026-11-10)
        long marched = AfterTheExtensions(attacker.GroupId, firstDeadline);
        Assert.That(AutonomousRvrEventLayer.GetRallyOrder(attacker.GroupId, eRealm.Albion, marched), Is.Null,
            "sixteen anonymous members are not the assigned groups' leaders: the assault fails instead of marching");
    }

    [Test]
    public void AGroupSmallerThanFourCannotAggregateToAnAssault()
    {
        string id = Guid.NewGuid().ToString();
        long opened = GameLoop.GameLoopTime;
        var objective = new AutonomousRvrEventLayer.LiveObjective(id, "Muster keep",
            AutonomousRvrEventLayer.Intent.AssaultKeep, eRealm.Hibernia, 200, 100, 100, 0, false, 0, 0, 5, 2);
        var opener = new AutonomousRvrEventLayer.Force(id + "-attack", eRealm.Albion, 8, 50, 1);
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(opener, [objective], opened, 0)?.TargetId, Is.EqualTo(id));
        var pair = new AutonomousRvrEventLayer.Force(id + "-pair", eRealm.Albion, 2, 50, 1);
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(pair, [objective], opened, 0)?.TargetId, Is.Not.EqualTo(id),
            "a pair does not aggregate (a lone bot may, to be merged into a party)");
        var four = new AutonomousRvrEventLayer.Force(id + "-four", eRealm.Albion, 4, 50, 1);
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(four, [objective], opened, 0)?.TargetId, Is.EqualTo(id),
            "four members are a group");
    }

    [Test]
    public void AWipedOutGroupLeavesTheEventAndDoesNotTakeAPlaceInItAgain()
    {
        string id = Guid.NewGuid().ToString();
        long opened = GameLoop.GameLoopTime;
        var objective = new AutonomousRvrEventLayer.LiveObjective(id, "Muster keep",
            AutonomousRvrEventLayer.Intent.AssaultKeep, eRealm.Hibernia, 200, 100, 100, 0, false, 0, 0, 5, 2);
        var attacker = new AutonomousRvrEventLayer.Force(id + "-attack", eRealm.Albion, 8, 50, 1);
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(attacker, [objective], opened, 0)?.TargetId, Is.EqualTo(id));
        Assert.That(AutonomousRvrEventLayer.WithdrawWipedForce(attacker.GroupId, opened + 10), Is.True);
        Assert.That(AutonomousRvrEventLayer.IsEventForce(attacker.GroupId, opened + 11), Is.False);
        // Owner 2026-11-12: the extra 30 minutes outside every event are gone; the wiped group goes back to patrol, and that holds it from opening one.
        Assert.That(AutonomousRvrPatrolLock.Holds(attacker.GroupId, opened + 20), Is.True, "the wiped group goes back to patrol");
        Assert.That(AutonomousRvrEventLayer.WithdrawWipedForce(attacker.GroupId, opened + 30), Is.False, "nothing left to withdraw from");
    }

    [Test]
    public void OneGroupAloneNeverMarchesHoweverManyBotsItHas()
    {
        string id = Guid.NewGuid().ToString();
        long opened = GameLoop.GameLoopTime;
        var objective = new AutonomousRvrEventLayer.LiveObjective(id, "Muster keep",
            AutonomousRvrEventLayer.Intent.AssaultKeep, eRealm.Hibernia, 200, 100, 100, 0, false, 0, 0, 5, 2);
        var attacker = new AutonomousRvrEventLayer.Force(id + "-attack", eRealm.Albion, 8, 50, 1);
        Assert.That(AutonomousRvrEventLayer.ChooseOrJoin(attacker, [objective], opened, 0)?.TargetId, Is.EqualTo(id));
        for (int member = 1; member <= 30; member++)
            AutonomousRvrEventLayer.ReportMusterAttendance(id, attacker.GroupId, 9000 + member, true, opened, null, default);
        long firstDeadline = opened + AutonomousRvrEventLayer.HomeMusterMilliseconds + 1;
        AutonomousRvrEventLayer.GetRallyOrder(attacker.GroupId, eRealm.Albion, firstDeadline);   // extended three times (owner 2026-11-10)
        long marched = AfterTheExtensions(attacker.GroupId, firstDeadline);
        Assert.That(AutonomousRvrEventLayer.GetRallyOrder(attacker.GroupId, eRealm.Albion, marched), Is.Null,
            "a single group is not a coalition: the assault is cancelled");
    }

    [TestCase(false, 33, ExpectedResult = false, TestName = "33 attackers at the camp are not yet an assault force")]
    [TestCase(false, 34, ExpectedResult = true, TestName = "34 attackers at the camp start the assault")]
    [TestCase(true, 20, ExpectedResult = true, TestName = "At the one-hour deadline 20 attackers still go in")]
    public bool TheAssaultStartsWithAViableForce(bool deadline, int attackers) =>
        RealmEventPolicy.SiegeReady(false, deadline, attackers, 0);
}
