using System;
using System.Collections.Generic;
using System.Linq;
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
            new[] { entrant, healer, otherRole }, DateTime.UtcNow, "cap");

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
            new[] { entrant, busyHealer, otherRole }, DateTime.UtcNow, "cap");

        Assert.That(action, Is.Not.Null);
        Assert.That(action!.BotId, Is.EqualTo(entrant.BotId));
        Assert.That(action.Role, Is.EqualTo(BotCharacterGenerator.Role.Healer));
    }

    [Test]
    public void GroupedNewEntrantLetsTheCapSlipWhenNoCandidateExists()
    {
        PopulationBotState entrant = Bot(10, inGroup: true);

        PopulationAction? action = PopulationPlan.DecideNewEntrant(entrant,
            new[] { entrant }, DateTime.UtcNow, "cap");

        Assert.That(action, Is.Null);
    }

    [Test]
    public void OfflineNewEntrantCanBeParkedSafely()
    {
        PopulationBotState entrant = Bot(10, online: false);

        PopulationAction? action = PopulationPlan.DecideNewEntrant(entrant,
            new[] { entrant }, DateTime.UtcNow, "cap");

        Assert.That(action, Is.Not.Null);
        Assert.That(action!.BotId, Is.EqualTo(entrant.BotId));
    }

    [Test]
    public void PartyQuotasKeepStealthInsideTheCap()
    {
        IReadOnlyDictionary<BotCharacterGenerator.Role, int> albion = PopulationPlan.RoleTargets(1, 80);
        IReadOnlyDictionary<BotCharacterGenerator.Role, int> midgard = PopulationPlan.RoleTargets(2, 80);
        IReadOnlyDictionary<BotCharacterGenerator.Role, int> level50 = PopulationPlan.RoleTargets(1, 302);
        Assert.Multiple(() =>
        {
            Assert.That(albion.Values.Sum(), Is.EqualTo(80));
            Assert.That(albion[BotCharacterGenerator.Role.Speed], Is.EqualTo(10));
            Assert.That(albion[BotCharacterGenerator.Role.Healer], Is.EqualTo(19));
            Assert.That(albion[BotCharacterGenerator.Role.Control], Is.EqualTo(10));
            Assert.That(albion[BotCharacterGenerator.Role.Tank], Is.EqualTo(9));
            Assert.That(albion[BotCharacterGenerator.Role.Attacker], Is.EqualTo(29));
            Assert.That(albion[BotCharacterGenerator.Role.Stealth], Is.EqualTo(3));

            Assert.That(midgard.Values.Sum(), Is.EqualTo(80));
            Assert.That(midgard[BotCharacterGenerator.Role.Speed], Is.EqualTo(10));
            Assert.That(midgard[BotCharacterGenerator.Role.Healer], Is.EqualTo(19));
            Assert.That(midgard[BotCharacterGenerator.Role.Control], Is.EqualTo(19));
            Assert.That(midgard[BotCharacterGenerator.Role.Tank], Is.EqualTo(10));
            Assert.That(midgard[BotCharacterGenerator.Role.Attacker], Is.EqualTo(19));
            Assert.That(midgard[BotCharacterGenerator.Role.Stealth], Is.EqualTo(3));

            Assert.That(level50.Values.Sum(), Is.EqualTo(302));
            Assert.That(level50[BotCharacterGenerator.Role.Speed], Is.EqualTo(37));
            Assert.That(level50[BotCharacterGenerator.Role.Healer], Is.EqualTo(73));
            Assert.That(level50[BotCharacterGenerator.Role.Control], Is.EqualTo(37));
            Assert.That(level50[BotCharacterGenerator.Role.Tank], Is.EqualTo(36));
            Assert.That(level50[BotCharacterGenerator.Role.Attacker], Is.EqualTo(110));
            Assert.That(level50[BotCharacterGenerator.Role.Stealth], Is.EqualTo(9));
        });
    }

    [Test]
    public void RebalanceMovesTheCurrentThirtySixToFortyNineToThePartyQuotas()
    {
        var states = new List<PopulationBotState>();
        long id = 1;
        Add(states, ref id, 1, Minstrel, 14);
        Add(states, ref id, 1, Cleric, 28);
        Add(states, ref id, 1, Sorcerer, 12);
        Add(states, ref id, 1, Paladin, 14);
        Add(states, ref id, 1, Wizard, 12);
        Add(states, ref id, 1, Wizard, 28, desired: "parked");
        Add(states, ref id, 1, Scout, 3, desired: "parked");

        PopulationBandResult result = PopulationPlan.ReconcileBand(1, PopulationBand.Levels36To49, 80,
            states, DateTime.UtcNow, "cap");

        Assert.That(result.Slip, Is.Null);
        Assert.That(result.Actions.Count, Is.EqualTo(40));
        foreach (PopulationAction action in result.Actions) Apply(states, action);
        Dictionary<BotCharacterGenerator.Role, int> active = states.Where(PopulationPlan.IsActive)
            .GroupBy(bot => bot.PrimaryRole).ToDictionary(group => group.Key, group => group.Count());
        Assert.Multiple(() =>
        {
            Assert.That(active[BotCharacterGenerator.Role.Speed], Is.EqualTo(10));
            Assert.That(active[BotCharacterGenerator.Role.Healer], Is.EqualTo(19));
            Assert.That(active[BotCharacterGenerator.Role.Control], Is.EqualTo(10));
            Assert.That(active[BotCharacterGenerator.Role.Tank], Is.EqualTo(9));
            Assert.That(active[BotCharacterGenerator.Role.Attacker], Is.EqualTo(29));
            Assert.That(active[BotCharacterGenerator.Role.Stealth], Is.EqualTo(3));
        });
    }

    [Test]
    public void QuotaSwapNeedsAParkedReplacement()
    {
        var states = new List<PopulationBotState>();
        long id = 1;
        Add(states, ref id, 1, Minstrel, 36, level: 50);
        Add(states, ref id, 1, Cleric, 73, level: 50);
        Add(states, ref id, 1, Sorcerer, 36, level: 50);
        Add(states, ref id, 1, Paladin, 36, level: 50);
        Add(states, ref id, 1, Wizard, 107, level: 50);
        Add(states, ref id, 1, Scout, 14, level: 50);

        PopulationBandResult result = PopulationPlan.ReconcileBand(1, PopulationBand.Level50, 302,
            states, DateTime.UtcNow, "cap");

        Assert.Multiple(() =>
        {
            Assert.That(result.Slip, Is.Null);
            Assert.That(result.Actions, Is.Empty, "no 50 is parked, so a quota swap would leave a hole");
        });
    }

    [Test]
    public void HighestParkedBotOfTheSameRoleIsResumed()
    {
        PopulationBotState oldLowHealer = Bot(10, level: 40, desired: "parked", effective: "parked",
            effectiveUtc: new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc).ToString("O"));
        PopulationBotState newHighHealer = Bot(11, level: 45, desired: "parked", effective: "parked",
            effectiveUtc: new DateTime(2026, 1, 2, 10, 0, 0, DateTimeKind.Utc).ToString("O"));
        PopulationBotState tank = Bot(12, classId: Paladin, level: 50, desired: "parked", effective: "parked",
            effectiveUtc: new DateTime(2025, 12, 1, 10, 0, 0, DateTimeKind.Utc).ToString("O"));

        PopulationBotState? choice = PopulationPlan.ChooseHighestParked(
            BotCharacterGenerator.Role.Healer, new[] { newHighHealer, tank, oldLowHealer });

        Assert.That(choice, Is.Not.Null);
        Assert.That(choice!.BotId, Is.EqualTo(newHighHealer.BotId));
    }

    [Test]
    public void MostExcessRoleParksItsLowestPausableLevel()
    {
        PopulationBotState low = Bot(10, classId: Wizard, level: 38, pausable: true);
        PopulationBotState high = Bot(11, classId: Wizard, level: 45, pausable: true);
        var targets = new Dictionary<BotCharacterGenerator.Role, int>
        {
            [BotCharacterGenerator.Role.Attacker] = 1,
        };

        PopulationBotState? choice = PopulationPlan.ChooseQuotaParkCandidate(
            new[] { high, low }, targets, DateTime.UtcNow);

        Assert.That(choice, Is.Not.Null);
        Assert.That(choice!.BotId, Is.EqualTo(low.BotId));
    }

    [Test]
    public void LowerLevelEntrantIsParkedBeforeAHigherSameRoleCandidate()
    {
        PopulationBotState entrant = Bot(10, level: 38, pausable: true);
        PopulationBotState candidate = Bot(11, level: 45, pausable: true);

        PopulationAction? action = PopulationPlan.DecideNewEntrant(entrant,
            new[] { entrant, candidate }, DateTime.UtcNow, "cap");

        Assert.That(action, Is.Not.Null);
        Assert.That(action!.BotId, Is.EqualTo(entrant.BotId));
    }

    [Test]
    public void HigherLevelEntrantLeavesTheLowerSameRoleCandidateParked()
    {
        PopulationBotState entrant = Bot(10, level: 48, pausable: true);
        PopulationBotState candidate = Bot(11, level: 40, pausable: true);

        PopulationAction? action = PopulationPlan.DecideNewEntrant(entrant,
            new[] { entrant, candidate }, DateTime.UtcNow, "cap");

        Assert.That(action, Is.Not.Null);
        Assert.That(action!.BotId, Is.EqualTo(candidate.BotId));
    }

    [Test]
    public void LowerLevelEntrantWithoutAPauseSlipsTheCap()
    {
        PopulationBotState entrant = Bot(10, level: 38);
        PopulationBotState candidate = Bot(11, level: 45, pausable: true);

        PopulationAction? action = PopulationPlan.DecideNewEntrant(entrant,
            new[] { entrant, candidate }, DateTime.UtcNow, "cap");

        Assert.That(action, Is.Null, "the higher candidate stays online and the cap retries next cycle");
    }

    [Test]
    public void EqualLevelEntrantIsParkedWhenPausable()
    {
        PopulationBotState entrant = Bot(10, level: 40, pausable: true);
        PopulationBotState candidate = Bot(11, level: 40, pausable: true);

        PopulationAction? action = PopulationPlan.DecideNewEntrant(entrant,
            new[] { entrant, candidate }, DateTime.UtcNow, "cap");

        Assert.That(action, Is.Not.Null);
        Assert.That(action!.BotId, Is.EqualTo(entrant.BotId));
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
    public void ParkedFlagUsesTheDesiredState()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PopulationPlan.IsParked("parked"), Is.True);
            Assert.That(PopulationPlan.IsParked("PARKED"), Is.True);
            Assert.That(PopulationPlan.IsParked("active"), Is.False);
            Assert.That(PopulationPlan.IsParked(null), Is.False);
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

    private static void Add(List<PopulationBotState> states, ref long id, int realm, int classId,
        int count, string desired = "active", int level = 36)
    {
        bool parked = string.Equals(desired, "parked", StringComparison.OrdinalIgnoreCase);
        for (int index = 0; index < count; index++)
            states.Add(Bot(id++, classId: classId, level: level, online: false, desired: desired,
                effective: parked ? "parked" : "active",
                effectiveUtc: parked ? new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc).ToString("O") : "",
                realm: realm));
    }

    private static void Apply(List<PopulationBotState> states, PopulationAction action)
    {
        int index = states.FindIndex(state => state.BotId == action.BotId);
        bool park = action.Kind == PopulationActionKind.Park;
        states[index] = states[index] with
        {
            Desired = park ? "parked" : "active",
            Effective = park ? "parked" : "active",
        };
    }
}
