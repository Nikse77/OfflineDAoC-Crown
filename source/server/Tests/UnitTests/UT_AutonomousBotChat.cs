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
}
