using System;
using NUnit.Framework;

namespace DOL.GS.Tests;

[TestFixture]
public class UT_AutonomousBotChat
{
    [TestCase("yo ciaradella can you stop complaining noob", "Ciaradella", true)]
    [TestCase("YO CIARADELLA CAN YOU STOP", "ciaradella", true)]
    [TestCase("Ciaradella?", "Ciaradella", true)]
    [TestCase("yo NotCiaradella", "Ciaradella", false)]
    public void DirectMentions_AreCaseInsensitiveWholeNames(string message, string name, bool expected)
    {
        Assert.That(AutonomousBotChatCoordinator.ContainsMention(message, name), Is.EqualTo(expected));
    }

    [Test]
    public void FactionLine_StartsWithTheLocalTimeOnlyWhenAsked()
    {
        var at = new DateTime(2026, 11, 19, 8, 5, 30);

        Assert.That(AutonomousBotChatCoordinator.FactionLine("Ragearrid", "We are moving to defend Caer Benowyc.", at),
            Is.EqualTo("08:05 (Ragearrid) <Faction> We are moving to defend Caer Benowyc."));
        Assert.That(AutonomousBotChatCoordinator.FactionLine("Ragearrid", "  hello  "), Is.EqualTo("(Ragearrid) <Faction> hello"),
            "a player's own faction chat and the bots' answers carry no time");
        Assert.That(AutonomousBotChatCoordinator.FactionLine("Ragearrid", "   ", at), Is.Null);
        Assert.That(AutonomousBotChatCoordinator.FactionLine("Ragearrid", new string('x', 500), at), Does.EndWith(new string('x', 240)));
        Assert.That(AutonomousBotChatCoordinator.FactionLine("Ragearrid", new string('x', 500), at).Length, Is.EqualTo("08:05 (Ragearrid) <Faction> ".Length + 240));
    }

    [Test]
    public void LeaderAnnouncements_SayWhatTheForceDoesButNeverAPatrol()
    {
        AutonomousRvrEventLayer.Plan PlanOf(AutonomousRvrEventLayer.Intent intent) =>
            new(intent, "rvr-keep-50", "Caer Benowyc", 1, 653430, 345890, 6280, false, "test");

        Assert.That(AutonomousRvrChatAnnouncer.Compose(PlanOf(AutonomousRvrEventLayer.Intent.Roam)), Is.Null, "owner 2026-11-19: no patrol messages");
        foreach (var intent in new[] { AutonomousRvrEventLayer.Intent.AssaultKeep, AutonomousRvrEventLayer.Intent.AssaultRelicKeep,
                     AutonomousRvrEventLayer.Intent.DefendEvent, AutonomousRvrEventLayer.Intent.HuntEnemy })
            Assert.That(AutonomousRvrChatAnnouncer.Compose(PlanOf(intent)), Is.Not.Null.And.Not.Empty, intent.ToString());
        Assert.That(AutonomousRvrChatAnnouncer.Compose(PlanOf(AutonomousRvrEventLayer.Intent.AssaultKeep)), Does.Contain("assault"));
    }

    [Test]
    public void LeaderAnnouncements_GroupForcesByRealmIntentAndTarget()
    {
        var plan = PlanOf(AutonomousRvrEventLayer.Intent.AssaultKeep);
        string key = AutonomousRvrChatAnnouncer.PlanKey(eRealm.Albion, plan);

        Assert.That(AutonomousRvrChatAnnouncer.PlanKey(eRealm.Albion, plan), Is.EqualTo(key));
        Assert.That(AutonomousRvrChatAnnouncer.PlanKey(eRealm.Midgard, plan), Is.Not.EqualTo(key), "different realm");
        Assert.That(AutonomousRvrChatAnnouncer.PlanKey(eRealm.Albion, plan with { Intent = AutonomousRvrEventLayer.Intent.DefendEvent }),
            Is.Not.EqualTo(key), "different intent");
        Assert.That(AutonomousRvrChatAnnouncer.PlanKey(eRealm.Albion, plan with { TargetId = "rvr-keep-51" }),
            Is.Not.EqualTo(key), "different target");
    }

    [Test]
    public void LeaderAnnouncements_PreferTheAttackingForceThenTheLargestGroup()
    {
        Assert.That(AutonomousRvrChatAnnouncer.Prefer(true, 2, "force-a", false, 8, "force-b"), Is.True,
            "an attacker speaks before a larger defender");
        Assert.That(AutonomousRvrChatAnnouncer.Prefer(false, 2, "force-a", true, 8, "force-b"), Is.False);
        Assert.That(AutonomousRvrChatAnnouncer.Prefer(false, 6, "force-a", false, 4, "force-b"), Is.True,
            "the largest group speaks when no attacker is present");
        Assert.That(AutonomousRvrChatAnnouncer.Prefer(false, 4, "force-a", false, 6, "force-b"), Is.False);
        Assert.That(AutonomousRvrChatAnnouncer.Prefer(false, 4, "force-a", false, 4, "force-b"), Is.True,
            "ties are deterministic");
        Assert.That(AutonomousRvrChatAnnouncer.Prefer(false, 4, "force-b", false, 4, "force-a"), Is.False);
    }

    [Test]
    public void LeaderAnnouncements_KeepTheRealmFloorAndTheTenMinuteObjectiveCooldown()
    {
        const long now = 1_000_000;

        Assert.That(AutonomousRvrChatAnnouncer.IsDue(now, long.MinValue, long.MinValue), Is.True);
        Assert.That(AutonomousRvrChatAnnouncer.IsDue(now, now - 119_999, long.MinValue), Is.False, "realm floor");
        Assert.That(AutonomousRvrChatAnnouncer.IsDue(now, now - 120_000, long.MinValue), Is.True, "realm floor elapsed");
        Assert.That(AutonomousRvrChatAnnouncer.IsDue(now, long.MinValue, now - 599_999), Is.False, "objective cooldown");
        Assert.That(AutonomousRvrChatAnnouncer.IsDue(now, long.MinValue, now - 600_000), Is.True, "objective cooldown elapsed");
    }

    private static AutonomousRvrEventLayer.Plan PlanOf(AutonomousRvrEventLayer.Intent intent,
        string targetId = "rvr-keep-50", string name = "Caer Benowyc") =>
        new(intent, targetId, name, 1, 653430, 345890, 6280, false, "test");
}
