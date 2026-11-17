using System;
using System.Collections.Generic;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_CheckBotHistory
{
    [Test]
    public void OnlyTheLastTenAreKeptNewestFirst()
    {
        var entries = new LinkedList<string>();
        for (int i = 1; i <= 12; i++) AutonomousBotCheckHistory.Push(entries, $"check {i}");
        Assert.That(entries, Has.Count.EqualTo(10));
        Assert.That(entries.First!.Value, Is.EqualTo("check 12"));
        Assert.That(entries.Last!.Value, Is.EqualTo("check 3"));
    }

    [Test]
    public void AnEntryHasTheTimeTheAskerTheBotAndTheCheck()
    {
        string entry = AutonomousBotCheckHistory.Format(new DateTime(2026, 11, 17, 7, 30, 5), "Andrea", "Wilaishelm", new[] { "Who: x", "Place: y" });
        Assert.That(entry, Does.StartWith("===== 2026-11-17 07:30:05  Wilaishelm  (asked by Andrea) ====="));
        Assert.That(entry, Does.Contain("Who: x").And.Contain("Place: y"));
    }
}
