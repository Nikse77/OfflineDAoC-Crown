using System;
using NUnit.Framework;
using OfflineDaoc.Launcher;

namespace DOL.GS.Tests;

[TestFixture]
public sealed class UT_PopulationParking
{
    private const int Cleric = 6, Paladin = 1, Wizard = 7, Scout = 3, Minstrel = 4, Sorcerer = 8;

    private static PopulationBotState Bot(long id, int classId = Cleric, int level = 36, bool online = true,
        bool retired = false, string desired = "active", string effective = "active", bool pausable = false,
        bool inGroup = false, string desiredReason = "", string resumedUtc = "", string effectiveUtc = "",
        string desiredUtc = "", int realm = 1) =>
        new(id, realm, level, classId, online, retired, desired, effective, pausable, inGroup,
            desiredUtc, effectiveUtc, resumedUtc, desiredReason);

    [Test]
    public void PrimaryRoleFollowsTheOwnerPriority()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PopulationPlan.PrimaryRole(Minstrel), Is.EqualTo(BotCharacterGenerator.Role.Speed));
            Assert.That(PopulationPlan.PrimaryRole(Cleric), Is.EqualTo(BotCharacterGenerator.Role.Healer));
            Assert.That(PopulationPlan.PrimaryRole(Sorcerer), Is.EqualTo(BotCharacterGenerator.Role.Control));
            Assert.That(PopulationPlan.PrimaryRole(Paladin), Is.EqualTo(BotCharacterGenerator.Role.Tank));
            Assert.That(PopulationPlan.PrimaryRole(Wizard), Is.EqualTo(BotCharacterGenerator.Role.Attacker));
            Assert.That(PopulationPlan.PrimaryRole(Scout), Is.EqualTo(BotCharacterGenerator.Role.Stealth));
        });
    }

    [Test]
    public void NewEntrantReplacesAPausableBotOfTheSameRole()
    {
        PopulationBotState entrant = Bot(10);
        PopulationBotState healer = Bot(11, pausable: true);
        PopulationBotState otherRole = Bot(12, classId: Paladin, pausable: true);

        PopulationAction? action = PopulationPlan.DecideNewEntrant(entrant,
            new[] { entrant, healer, otherRole }, DateTime.UtcNow, new Random(1), "cap");

        Assert.That(action, Is.Not.Null);
        Assert.That(action!.BotId, Is.EqualTo(healer.BotId));
        Assert.That(action.Kind, Is.EqualTo(PopulationActionKind.Park));
        Assert.That(action.Role, Is.EqualTo(BotCharacterGenerator.Role.Healer));
    }

    [Test]
    public void NewEntrantIsParkedWhenNoSameRoleCandidateIsPausable()
    {
        PopulationBotState entrant = Bot(10, pausable: true);
        PopulationBotState busyHealer = Bot(11, pausable: false);
        PopulationBotState otherRole = Bot(12, classId: Paladin, pausable: true);

        PopulationAction? action = PopulationPlan.DecideNewEntrant(entrant,
            new[] { entrant, busyHealer, otherRole }, DateTime.UtcNow, new Random(1), "cap");

        Assert.That(action, Is.Not.Null);
        Assert.That(action!.BotId, Is.EqualTo(entrant.BotId));
        Assert.That(action.Role, Is.EqualTo(BotCharacterGenerator.Role.Healer));
    }

    [Test]
    public void GroupedNewEntrantLetsTheCapSlipWhenNoCandidateExists()
    {
        PopulationBotState entrant = Bot(10, inGroup: true);

        PopulationAction? action = PopulationPlan.DecideNewEntrant(entrant,
            new[] { entrant }, DateTime.UtcNow, new Random(1), "cap");

        Assert.That(action, Is.Null);
    }

    [Test]
    public void OfflineNewEntrantCanBeParkedSafely()
    {
        PopulationBotState entrant = Bot(10, online: false);

        PopulationAction? action = PopulationPlan.DecideNewEntrant(entrant,
            new[] { entrant }, DateTime.UtcNow, new Random(1), "cap");

        Assert.That(action, Is.Not.Null);
        Assert.That(action!.BotId, Is.EqualTo(entrant.BotId));
    }

    [Test]
    public void BacklogParksTheLeastImportantRoleFirst()
    {
        PopulationBotState speed = Bot(10, classId: Minstrel, pausable: true);
        PopulationBotState healer = Bot(11, pausable: true);
        PopulationBotState attacker = Bot(12, classId: Wizard, pausable: true);
        PopulationBotState stealth = Bot(13, classId: Scout, pausable: true);

        PopulationBotState? choice = PopulationPlan.ChooseBacklogCandidate(
            new[] { speed, healer, attacker, stealth }, DateTime.UtcNow, new Random(1));

        Assert.That(choice, Is.Not.Null);
        Assert.That(choice!.BotId, Is.EqualTo(stealth.BotId));
        Assert.That(choice.PrimaryRole, Is.EqualTo(BotCharacterGenerator.Role.Stealth));
    }

    [Test]
    public void OldestParkedBotOfTheSameRoleIsResumed()
    {
        PopulationBotState oldHealer = Bot(10, desired: "parked", effective: "parked",
            effectiveUtc: new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc).ToString("O"));
        PopulationBotState newHealer = Bot(11, desired: "parked", effective: "parked",
            effectiveUtc: new DateTime(2026, 1, 2, 10, 0, 0, DateTimeKind.Utc).ToString("O"));
        PopulationBotState tank = Bot(12, classId: Paladin, desired: "parked", effective: "parked",
            effectiveUtc: new DateTime(2025, 12, 1, 10, 0, 0, DateTimeKind.Utc).ToString("O"));

        PopulationBotState? choice = PopulationPlan.ChooseOldestParked(
            BotCharacterGenerator.Role.Healer, new[] { newHealer, tank, oldHealer });

        Assert.That(choice, Is.Not.Null);
        Assert.That(choice!.BotId, Is.EqualTo(oldHealer.BotId));
    }

    [Test]
    public void ResumeProtectionLastsTwentyFourHours()
    {
        DateTime now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
        PopulationBotState recent = Bot(10, desiredReason: "Auto resume",
            resumedUtc: now.AddHours(-23).ToString("O"));
        PopulationBotState old = Bot(11, desiredReason: "Resume",
            resumedUtc: now.AddHours(-25).ToString("O"));
        PopulationBotState normal = Bot(12, desiredReason: "Park",
            resumedUtc: now.AddHours(-1).ToString("O"));

        Assert.Multiple(() =>
        {
            Assert.That(PopulationPlan.IsProtectedFromParking(recent, now), Is.True);
            Assert.That(PopulationPlan.IsProtectedFromParking(old, now), Is.False);
            Assert.That(PopulationPlan.IsProtectedFromParking(normal, now), Is.False);
        });
    }

    [Test]
    public void DesiredParkedAndRetiredBotsAreNotActive()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PopulationPlan.IsActive(Bot(10, desired: "parked")), Is.False);
            Assert.That(PopulationPlan.IsActive(Bot(11, retired: true)), Is.False);
            Assert.That(PopulationPlan.IsActive(Bot(12)), Is.True);
        });
    }
}
