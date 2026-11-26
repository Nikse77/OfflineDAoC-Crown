using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OfflineDaoc.Launcher;

namespace DOL.GS.Tests;

/// <summary>
/// The class the dashboard gives a new autonomous bot (BotCharacterGenerator.ChooseBalancedClass). Owner 2026-11-11: the Friar
/// heals, and Albion's healers are two thirds Cleric and one third Friar. The other realms keep the plain role balance.
/// </summary>
[TestFixture]
public sealed class UT_BotCharacterGenerator
{
    private const int Cleric = 6, Friar = 10, Paladin = 1, Minstrel = 4;
    private static readonly int[] Albion = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 19];
    private static readonly int[] Midgard = [21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32];

    /// <summary>The Albion roster of 2026-11-11 (895 bots) by class id.</summary>
    private static Dictionary<int, int> AlbionToday() => new()
    {
        [1] = 112, [2] = 30, [3] = 39, [4] = 112, [5] = 52, [6] = 224, [7] = 37, [8] = 60, [9] = 39, [10] = 44, [11] = 37, [12] = 46,
        [13] = 36, [19] = 27,
    };

    private static Dictionary<int, int> Grow(int[] pool, Dictionary<int, int> roster, int bots, int seed)
    {
        var random = new Random(seed);
        for (int index = 0; index < bots; index++)
        {
            int id = BotCharacterGenerator.ChooseBalancedClass(pool, roster, random);
            roster[id] = (roster.TryGetValue(id, out int have) ? have : 0) + 1;
        }
        return roster;
    }

    private static int Count(Dictionary<int, int> roster, int id) => roster.TryGetValue(id, out int count) ? count : 0;

    [Test]
    public void TheFriarIsAHealerAndNothingElse()
    {
        Assert.That(BotCharacterGenerator.RolesOf(Friar), Is.EqualTo(BotCharacterGenerator.Role.Healer));
        Assert.That(BotCharacterGenerator.RolesOf(Cleric), Is.EqualTo(BotCharacterGenerator.Role.Healer));
        Assert.That(BotCharacterGenerator.RolesOf(Paladin), Is.EqualTo(BotCharacterGenerator.Role.Tank));
    }

    [Test]
    public void AnAlbionRosterBuiltFromNothingKeepsTwoClericsForEveryFriar()
    {
        // 1344 bots: the healers are 2/8 = 336, of which 224 Clerics and 112 Friars.
        Dictionary<int, int> roster = Grow(Albion, new Dictionary<int, int>(), 1344, seed: 1);
        Assert.That(Count(roster, Cleric), Is.EqualTo(224).Within(2));
        Assert.That(Count(roster, Friar), Is.EqualTo(112).Within(2));
        Assert.That(Count(roster, Cleric) + Count(roster, Friar), Is.EqualTo(336).Within(2));
        // The other roles keep the party of eight: one speed, one tank and one control each at 1/8.
        Assert.That(Count(roster, Minstrel), Is.EqualTo(168).Within(3));
        Assert.That(Count(roster, Paladin), Is.EqualTo(168).Within(3));
    }

    private static readonly int[] Hibernia = [40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 55, 56];

    [Test]
    public void TheMidgardRosterKeepsTheNewPartyShares()
    {
        // Owner 2026-11-22: two healers, two controllers (Spiritmaster and Shaman), one tank, one speed and two attackers
        // (one caster and one melee) in a party of eight.
        int[] midgard = [21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32];
        Dictionary<int, int> roster = Grow(midgard, new Dictionary<int, int>(), 1120, seed: 7);
        Assert.That(Count(roster, 26), Is.EqualTo(280).Within(10), "2/8 Healer");
        Assert.That(Count(roster, 27), Is.EqualTo(140).Within(10), "1/8 Spiritmaster");
        Assert.That(Count(roster, 28), Is.EqualTo(140).Within(10), "1/8 Shaman");
        Assert.That(Count(roster, 24), Is.EqualTo(140).Within(10), "1/8 Skald");
        Assert.That(Count(roster, 21) + Count(roster, 22), Is.EqualTo(140).Within(12), "1/8 tank");
        Assert.That(Count(roster, 31) + Count(roster, 32), Is.EqualTo(140).Within(12), "1/8 melee");
        Assert.That(Count(roster, 29) + Count(roster, 30), Is.EqualTo(140).Within(12), "1/8 caster");
        Assert.That(Count(roster, 30), Is.LessThanOrEqualTo((int)(0.02 * 1120) + 1), "the Bonedancer is capped at 2%");
        // Without the Thane (a partial pool) the Warrior is simply the tank.
        int[] noThane = midgard.Where(id => id != 21).ToArray();
        Dictionary<int, int> alone = Grow(noThane, new Dictionary<int, int>(), 800, seed: 8);
        Assert.That(Count(alone, 22), Is.EqualTo(100).Within(8));
    }

    [Test]
    public void TheSpiritmasterAndTheShamanAreTheControlAndTheRunemasterAttacks()
    {
        Assert.That(BotCharacterGenerator.RolesOf(27), Is.EqualTo(BotCharacterGenerator.Role.Control));
        Assert.That(BotCharacterGenerator.RolesOf(28), Is.EqualTo(BotCharacterGenerator.Role.Control));
        Assert.That(BotCharacterGenerator.RolesOf(29), Is.EqualTo(BotCharacterGenerator.Role.Attacker));
        // Albion's control is the Sorcerer and the Theurgist at 1/8.
        Dictionary<int, int> albion = Grow(Albion, new Dictionary<int, int>(), 1344, seed: 11);
        Assert.That(Count(albion, 5) + Count(albion, 8), Is.EqualTo(168).Within(10), "Albion control stays at 1/8");
    }

    [Test]
    public void AHiberniaRosterBuiltFromNothingIsTreatedLikeAlbion()
    {
        // Owner 2026-11-16: the Druid is the Cleric (two thirds of the healers), the Warden the Friar (one third), the Bard the
        // Minstrel (the speed place, no control). 1344 bots: healers 336 (224 Druids, 112 Wardens), speed 168.
        Dictionary<int, int> roster = Grow(Hibernia, new Dictionary<int, int>(), 1344, seed: 6);
        Assert.That(Count(roster, 47), Is.EqualTo(224).Within(3));
        Assert.That(Count(roster, 46), Is.EqualTo(112).Within(3));
        Assert.That(Count(roster, 48), Is.EqualTo(168).Within(4));
        Assert.That(BotCharacterGenerator.RolesOf(48), Is.EqualTo(BotCharacterGenerator.Role.Speed));
        Assert.That(BotCharacterGenerator.RolesOf(47), Is.EqualTo(BotCharacterGenerator.Role.Healer));
    }

    [Test]
    public void TodaysAlbionRosterGetsFriarsAndNoClericsUntilTheShareIsReached()
    {
        // Cleric 224 (25.0%) and Friar 44 (4.9%): the Cleric is far over its 1/6 part, the Friar far under its 1/12 part.
        Dictionary<int, int> roster = AlbionToday();
        Dictionary<int, int> before = new(roster);
        Grow(Albion, roster, 100, seed: 2);
        Assert.That(Count(roster, Cleric) - Count(before, Cleric), Is.EqualTo(0));
        // The 78 Scouts and Infiltrators of that roster are not counted as attackers (owner 2026-11-22: the stealth classes take no
        // share of the roster; the existing ones are still Role.Stealth), so the attackers lack more and take a larger share of the
        // 100 new bots.
        Assert.That(Count(roster, Friar) - Count(before, Friar), Is.InRange(10, 25));
    }

    [Test]
    public void TheFirstNewClericComesWhenTheRosterReachesTheSplit()
    {
        // The Cleric part is 1/6 of the roster: 224 Clerics are exactly that at 1344 bots, so none is added before. The other
        // gaps can still be larger for a while: the first new Cleric comes a few dozen bots after the split.
        Dictionary<int, int> roster = AlbionToday();
        int added = 0;
        var random = new Random(3);
        while (added < 1000)
        {
            int id = BotCharacterGenerator.ChooseBalancedClass(Albion, roster, random);
            roster[id] = Count(roster, id) + 1;
            added++;
            if (id == Cleric) break;
        }
        int total = roster.Values.Sum();
        Assert.That(added, Is.InRange(440, 520));
        Assert.That(total, Is.InRange(1335, 1415));
    }

    [TestCase(12, 4242)]
    [TestCase(30, 4243)]
    [TestCase(55, 4244)]
    public void TheNecromancerTheBonedancerAndTheAnimistAreAtMostTwoPercentOfTheRoster(int cappedClass, int seed)
    {
        int[] pool = [Paladin, Minstrel, Cleric, Friar, 2, 3, 5, 7, 8, 9, 11, 13, 19, cappedClass];
        Dictionary<int, int> roster = new();
        var random = new Random(seed);
        for (int bots = 1; bots <= 1500; bots++)
        {
            int id = BotCharacterGenerator.ChooseBalancedClass(pool, roster, random);
            roster[id] = Count(roster, id) + 1;
            Assert.That(Count(roster, cappedClass), Is.LessThanOrEqualTo(BotCharacterGenerator.CappedClassMaxShare * bots + 1e-9),
                $"after {bots} bots");
        }
        Assert.That(Count(roster, cappedClass), Is.GreaterThan(0), "the class is still made once the roster is big enough");
    }

    [TestCase(1, 5151)]
    [TestCase(2, 5152)]
    [TestCase(3, 5153)]
    public void TheStealthClassesTakeNoShareOfTheRosterInAnyRealm(int realm, int seed)
    {
        int[] stealth = realm switch { 1 => [3, 9], 2 => [23, 25], _ => [49, 50] };
        int[] pool = realm switch
        {
            1 => [Paladin, Minstrel, Cleric, Friar, 2, 3, 5, 7, 8, 9, 11, 13, 19],
            2 => [24, 26, 28, 21, 22, 23, 25, 27, 29, 31, 32, 44, 45],
            _ => [48, 47, 46, 40, 41, 42, 43, 49, 50, 56, 45, 44, 22],
        };
        Dictionary<int, int> roster = new();
        var random = new Random(seed);
        for (int bots = 1; bots <= 1500; bots++)
        {
            int id = BotCharacterGenerator.ChooseBalancedClass(pool, roster, random);
            roster[id] = Count(roster, id) + 1;
            Assert.That(stealth, Does.Not.Contain(id), $"after {bots} bots");
        }
        Assert.That(stealth.Sum(s => Count(roster, s)), Is.EqualTo(0),
            "owner 2026-11-22: no stealth class is rolled in any realm");
        Assert.That(BotCharacterGenerator.RolesOf(stealth[0]), Is.EqualTo(BotCharacterGenerator.Role.Stealth),
            "the class is still recognized for an existing bot or a manual spawn");
    }

    // Owner 2026-11-22: 3% of the realm's normal bots, created on top; 100 normal bots make 103 with 3 stealth. The stealth
    // already in the realm count; a realm already at or above the share gets none.
    [TestCase(100, 0, 3)]
    [TestCase(100, 3, 0)]
    [TestCase(100, 1, 2)]
    [TestCase(80, 0, 3)]
    [TestCase(8, 0, 1)]
    [TestCase(320, 0, 10)]
    [TestCase(320, 10, 0)]
    [TestCase(320, 16, 0)]
    [TestCase(0, 0, 0)]
    public void TheStealthQuotaIsThreePercentAddedOnTop(int normalBots, int stealthBots, int expected) =>
        Assert.That(BotCharacterGenerator.StealthToAdd(normalBots, stealthBots), Is.EqualTo(expected));

    [Test]
    public void TenBatchesOfEightDoNotMultiplyTheStealthQuota()
    {
        int normalBots = 0, stealthBots = 0;
        for (int batch = 0; batch < 10; batch++)
        {
            normalBots += 8;
            stealthBots += BotCharacterGenerator.StealthToAdd(normalBots, stealthBots);
        }
        Assert.That(normalBots, Is.EqualTo(80));
        Assert.That(stealthBots, Is.EqualTo(3), "3% of 80 normal bots is 2.4, so 3 stealth, not one per batch");
    }

    [TestCase(1, 3, 9)]
    [TestCase(2, 23, 25)]
    [TestCase(3, 49, 50)]
    public void AStealthBotTakesOneOfTheRealmStealthClassesAndKeepsThemBalanced(int realm, int first, int second)
    {
        var counts = new Dictionary<int, int>();
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < 10; index++)
        {
            BotCharacterGenerator.Identity identity = BotCharacterGenerator.GenerateStealth(realm, reserved, true, counts);
            Assert.That(identity.ClassId, Is.EqualTo(first).Or.EqualTo(second));
        }
        Assert.That(counts[first], Is.EqualTo(5));
        Assert.That(counts[second], Is.EqualTo(5));
    }

    [Test]
    public void MidgardHasTwoHealerPartsAndOneControllerShaman()
    {
        // Owner 2026-11-22: the healers are 2/8 (200 of 800, the Healer alone); the Shaman is 1/8 of the control (100).
        Dictionary<int, int> roster = Grow(Midgard, new Dictionary<int, int>(), 800, seed: 4);
        Assert.That(Count(roster, 26), Is.EqualTo(200).Within(8), "2/8 Healer");
        Assert.That(Count(roster, 28), Is.EqualTo(100).Within(8), "1/8 Shaman controller");
    }

    [Test]
    public void MidgardAttackersAreHalfMeleeAndHalfCastersAndTheOtherRealmsKeepTheirShares()
    {
        // Midgard (1,120): one melee and one caster in a party of eight (1/8 each); the classes of each part are equal, the Bonedancer
        // capped at 2%.
        Dictionary<int, int> midgard = Grow(Midgard, new Dictionary<int, int>(), 1120, seed: 21);
        Assert.That(Count(midgard, 31) + Count(midgard, 32), Is.EqualTo(140).Within(12), "1/8 melee");
        Assert.That(Count(midgard, 29) + Count(midgard, 30), Is.EqualTo(140).Within(12), "1/8 casters");
        Assert.That(Count(midgard, 31), Is.EqualTo(70).Within(12), "the Berserker");
        Assert.That(Count(midgard, 32), Is.EqualTo(70).Within(12), "the Savage");
        // Albion (1,344): the attackers are 3/8 = 504; two thirds melee (the Armsman, the Mercenary and the Reaver about 112 each)
        // and one third casters (the Wizard and the Cabalist about 71 each; the Necromancer is capped at 2%).
        Dictionary<int, int> albion = Grow(Albion, new Dictionary<int, int>(), 1344, seed: 22);
        foreach (int id in new[] { 2, 11, 19 })
            Assert.That(Count(albion, id), Is.EqualTo(112).Within(12), $"Albion melee class {id}");
        foreach (int id in new[] { 7, 13 })
            Assert.That(Count(albion, id), Is.EqualTo(71).Within(10), $"Albion caster class {id}");
        // Hibernia (1,344): the Blademaster and the Valewalker about 168 each; the Eldritch takes the rest of the caster third
        // (about 141; the Animist is capped at 2%).
        Dictionary<int, int> hibernia = Grow(Hibernia, new Dictionary<int, int>(), 1344, seed: 23);
        foreach (int id in new[] { 43, 56 })
            Assert.That(Count(hibernia, id), Is.EqualTo(168).Within(15), $"Hibernia melee class {id}");
        Assert.That(Count(hibernia, 40), Is.EqualTo(141).Within(12), "Hibernia Eldritch");
    }

    [Test]
    public void AShamanWithNoHealerInThePoolIsStillAController()
    {
        int[] noHealer = Midgard.Where(id => id != 26).ToArray();
        Dictionary<int, int> roster = Grow(noHealer, new Dictionary<int, int>(), 800, seed: 6);
        Assert.That(Count(roster, 28), Is.EqualTo(100).Within(8), "1/8 Shaman controller");
    }

    [Test]
    public void TheSplitNeedsBothClassesInThePool()
    {
        // A pool without the Friar (an old or partial list) is not split: the Cleric alone is the healer share.
        int[] withoutFriar = Albion.Where(id => id != Friar).ToArray();
        Dictionary<int, int> roster = Grow(withoutFriar, new Dictionary<int, int>(), 800, seed: 5);
        Assert.That(Count(roster, Cleric), Is.EqualTo(200).Within(4));
        Assert.That(Count(roster, Friar), Is.EqualTo(0));
    }

    [TestCase(1, 0L)]
    [TestCase(2, 50L)]
    [TestCase(30, 639999950L)]
    [TestCase(49, 137999999950L)]
    [TestCase(50, 169999999950L)]
    public void NewBotsStartAtTheLevelThreshold(int level, long expected) =>
        Assert.That(BotCharacterGenerator.ExperienceForLevel(level), Is.EqualTo(expected));

    [Test]
    public void TheDashboardKnowsEveryClassWithItsRealm()
    {
        var classes = BotCharacterGenerator.AllClasses();
        Assert.That(classes.Any(entry => entry.Realm == 1 && entry.ClassId == 3 && entry.ClassName == "Scout"), Is.True);
        Assert.That(classes.Any(entry => entry.Realm == 2 && entry.ClassId == 25 && entry.ClassName == "Hunter"), Is.True);
        Assert.That(classes.Any(entry => entry.Realm == 3 && entry.ClassId == 49 && entry.ClassName == "Nightshade"), Is.True);
        Assert.That(BotCharacterGenerator.ClassNameOf(1, 3), Is.EqualTo("Scout"));
        Assert.That(BotCharacterGenerator.ClassNameOf(1, 25), Is.Null, "the Hunter is not an Albion class");
    }

    [Test]
    public void AChosenClassKeepsItsRealmAndClass()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < 50; index++)
        {
            BotCharacterGenerator.Identity identity = BotCharacterGenerator.GenerateClass(1, 3, names);
            Assert.That(identity.Realm, Is.EqualTo(1));
            Assert.That(identity.ClassId, Is.EqualTo(3));
            Assert.That(identity.ClassName, Is.EqualTo("Scout"));
            Assert.That(names, Does.Contain(identity.Name));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            BotCharacterGenerator.GenerateClass(1, 25, new HashSet<string>()));
    }
}
