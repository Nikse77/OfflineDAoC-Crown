using System;
using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-22: bulk dashboard commands no longer run in one game tick.</summary>
[TestFixture]
public class UT_AutonomousOwnerCommandPlan
{
    private static AutonomousOwnerCommandPlan.Command Command(long id, long bot, string type) => new(id, bot, type);
    private static readonly AutonomousOwnerCommandPlan.Running[] Nothing = Array.Empty<AutonomousOwnerCommandPlan.Running>();

    [Test]
    public void EveryResumeRunsInTheBackgroundInOrder()
    {
        var (background, gameLoop) = AutonomousOwnerCommandPlan.Next(
            Enumerable.Range(1, 300).Reverse().Select(id => Command(id, 1000 + id, "Resume")), Nothing);
        Assert.That(background.Select(command => command.CommandId), Is.EqualTo(Enumerable.Range(1, 300).Select(id => (long)id)));
        Assert.That(gameLoop, Is.Empty);
    }

    [TestCase("Delete")]
    [TestCase("Park")]
    public void DeletionsAndParkingsStartAFewPerPass(string type)
    {
        var (background, gameLoop) = AutonomousOwnerCommandPlan.Next(
            Enumerable.Range(1, 50).Select(id => Command(id, 1000 + id, type)), Nothing);
        Assert.That(background, Is.Empty);
        Assert.That(gameLoop.Select(command => command.CommandId), Is.EqualTo(new long[] { 1, 2, 3, 4 }));
    }

    [Test]
    public void UnfinishedDeletionsCountTowardTheLimit()
    {
        var running = Enumerable.Range(1, 3).Select(bot => new AutonomousOwnerCommandPlan.Running(bot, true)).ToArray();
        var (_, gameLoop) = AutonomousOwnerCommandPlan.Next(
            Enumerable.Range(1, 5).Select(id => Command(id, 1000 + id, "Delete")), running);
        Assert.That(gameLoop, Has.Count.EqualTo(1));
    }

    [Test]
    public void OtherCommandsAreNotLimited()
    {
        var (_, gameLoop) = AutonomousOwnerCommandPlan.Next(
            Enumerable.Range(1, 5).Select(id => Command(id, 1000 + id, "Delete")).Append(Command(6, 2000, "TeleportToBot")), Nothing);
        Assert.That(gameLoop.Select(command => command.CommandId), Does.Contain(6L));
    }

    [Test]
    public void ABotsNextCommandWaitsForTheOneBefore()
    {
        var (background, gameLoop) = AutonomousOwnerCommandPlan.Next(
            new[] { Command(1, 7, "Park"), Command(2, 7, "Resume") }, Nothing);
        Assert.That(gameLoop.Select(command => command.CommandId), Is.EqualTo(new long[] { 1 }));
        Assert.That(background, Is.Empty);
    }

    [Test]
    public void ACommandLeftForLaterIsNotOvertaken()
    {
        var pending = Enumerable.Range(1, 5).Select(id => Command(id, 1000 + id, "Park")).Append(Command(6, 1005, "Resume"));
        var (background, _) = AutonomousOwnerCommandPlan.Next(pending, Nothing);
        Assert.That(background, Is.Empty);
    }

    [Test]
    public void ABotWithARunningCommandWaits()
    {
        var (background, gameLoop) = AutonomousOwnerCommandPlan.Next(new[] { Command(2, 7, "Resume") },
            new[] { new AutonomousOwnerCommandPlan.Running(7, true) });
        Assert.That(background, Is.Empty);
        Assert.That(gameLoop, Is.Empty);
    }
}
