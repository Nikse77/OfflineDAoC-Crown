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
    public void TheWarriorIsHalfTheTanksAndTheRestAttackersAndMidgardKeepsItsShares()
    {
        // Owner 2026-11-16: the Warrior tanks or attacks. Tank share (1/8) is half Thane, half Warrior; the Warriors beyond that count
        // as attackers. One bot counts in one role only: counted in two it left a slack that the random tail gave to the control
        // classes (18.9% instead of 12.5%).
        int[] midgard = [21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32];
        Dictionary<int, int> roster = Grow(midgard, new Dictionary<int, int>(), 1120, seed: 7);
        // Owner 2026-11-21: the three attacker places of a party are two melee and one caster, so the attackers' share (364 of 1,120) is two
        // thirds melee (243, in three equal parts of 81: the Berserker, the Savage and the Warrior beyond the tank half) and a third casters
        // (121, less the Bonedancer's 22, in three parts of 33: the Spiritmaster and the Runemaster together beyond the control, and the Shaman
        // beyond its third of the healers). So the Spiritmaster and the Runemaster together are the control (140) and two parts (about 206),
        // the Warrior half the tanks (70) and a part (about 151), the Shaman a third of the healers (93) and a part (about 126).
        int casters = Count(roster, 27) + Count(roster, 29);
        Assert.That(casters, Is.InRange(185, 230), "control and attackers: Spiritmaster and Runemaster");
        Assert.That(Count(roster, 31), Is.InRange(62, 100), "attackers: the Berserker");
        Assert.That(Count(roster, 32), Is.InRange(62, 100), "attackers: the Savage");
        Assert.That(Count(roster, 24), Is.EqualTo(140).Within(8), "speed: Skald");
        Assert.That(Count(roster, 21), Is.EqualTo(70).Within(8), "tank: the Thane's half");
        Assert.That(Count(roster, 22), Is.InRange(130, 175), "the Warriors' half of the tanks and a part of the attackers");
        // Without the Thane (a partial pool) the Warrior is simply the tank.
        int[] noThane = midgard.Where(id => id != 21).ToArray();
        Dictionary<int, int> alone = Grow(noThane, new Dictionary<int, int>(), 800, seed: 8);
        Assert.That(Count(alone, 22), Is.EqualTo(100).Within(6));
    }

    [Test]
    public void TheSpiritmasterAndTheRunemasterAreControlAndAttackersAndOtherRealmsAreUnchanged()
    {
        Assert.That(BotCharacterGenerator.RolesOf(27), Is.EqualTo(BotCharacterGenerator.Role.Control));
        Assert.That(BotCharacterGenerator.RolesOf(29), Is.EqualTo(BotCharacterGenerator.Role.Control));
        // Without both of them in the pool nothing changes: Albion's control is the Sorcerer and the Theurgist at 1/8.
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
        // The 78 Scouts and Infiltrators of that roster are no longer counted as attackers (owner 2026-11-16: stealth classes have a
        // part of their own), so the attackers lack more and take a larger share of the 100 new bots.
        Assert.That(Count(roster, Friar) - Count(before, Friar), Is.InRange(10, 25));
    }

    [Test]
    public void TheFirstNewClericComesWhenTheRosterReachesTheSplit()
    {
        // The Cleric part is 1/6 of the roster: 224 Clerics are exactly that at 1344 bots, so none is added before.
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
        Assert.That(added, Is.InRange(440, 470));
        Assert.That(total, Is.InRange(1335, 1365));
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
    public void TheStealthClassesTogetherAreAtMostFivePercentAndAreNotAttackers(int realm, int seed)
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
            Assert.That(stealth.Sum(s => Count(roster, s)), Is.LessThanOrEqualTo(BotCharacterGenerator.StealthMaxShare * bots + 1e-9),
                $"after {bots} bots");
        }
        Assert.That(stealth.Sum(s => Count(roster, s)), Is.GreaterThan(1000 * 0.05 - 1), "they are still made, up to their part");
        Assert.That(BotCharacterGenerator.RolesOf(stealth[0]), Is.EqualTo(BotCharacterGenerator.Role.Stealth));
    }

    [Test]
    public void MidgardHealersAreTwoThirdsHealerAndAThirdShamanAndTheShamansBeyondAttack()
    {
        // Owner 2026-11-21: the healers' share (200 of 800) is two thirds Healer (133) and a third Shaman (67); the Shamans beyond that
        // are casters among the attackers, with a part of about 24 (a third of 260, less the Bonedancer's 16, in three parts).
        Dictionary<int, int> roster = Grow(Midgard, new Dictionary<int, int>(), 800, seed: 4);
        Assert.That(Count(roster, 26), Is.EqualTo(133).Within(6));
        Assert.That(Count(roster, 28), Is.InRange(78, 105), "a third of the healers and a part of the attackers");
    }

    [Test]
    public void TheAttackersAreTwoThirdsMeleeAndAThirdCastersAndEachTypeIsCutInEqualParts()
    {
        // Midgard (1,120): the melee (Berserker, Savage, the Warrior beyond the tank half) about 81 each; the casters about 33 each (the
        // Spiritmaster and the Runemaster together, beyond the control, 66; the Shaman beyond a third of the healers, 33).
        Dictionary<int, int> midgard = Grow(Midgard, new Dictionary<int, int>(), 1120, seed: 21);
        Assert.That(Count(midgard, 31), Is.EqualTo(81).Within(20));
        Assert.That(Count(midgard, 32), Is.EqualTo(81).Within(20));
        Assert.That(Count(midgard, 22) - 70, Is.EqualTo(81).Within(20), "the Warrior beyond the tank half");
        Assert.That(Count(midgard, 27) + Count(midgard, 29) - 140, Is.EqualTo(66).Within(24), "the Spiritmaster and the Runemaster beyond the control");
        Assert.That(Count(midgard, 28) - 93, Is.EqualTo(33).Within(14), "the Shaman beyond the third of the healers");
        // Albion (1,344): the Armsman, the Mercenary and the Reaver about 97 each; the Wizard and the Cabalist about 59 each.
        Dictionary<int, int> albion = Grow(Albion, new Dictionary<int, int>(), 1344, seed: 22);
        foreach (int id in new[] { 2, 11, 19 })
            Assert.That(Count(albion, id), Is.EqualTo(97).Within(22), $"Albion melee class {id}");
        foreach (int id in new[] { 7, 13 })
            Assert.That(Count(albion, id), Is.EqualTo(59).Within(18), $"Albion caster class {id}");
        // Hibernia (1,344): the Blademaster and the Valewalker about 146 each; the Eldritch about 119 (the Animist is capped).
        Dictionary<int, int> hibernia = Grow(Hibernia, new Dictionary<int, int>(), 1344, seed: 23);
        foreach (int id in new[] { 43, 56 })
            Assert.That(Count(hibernia, id), Is.EqualTo(146).Within(26), $"Hibernia melee class {id}");
        Assert.That(Count(hibernia, 40), Is.EqualTo(119).Within(26), "Hibernia Eldritch");
    }

    [Test]
    public void AShamanWithNoHealerInThePoolIsPlainlyAHealer()
    {
        int[] noHealer = Midgard.Where(id => id != 26).ToArray();
        Dictionary<int, int> roster = Grow(noHealer, new Dictionary<int, int>(), 800, seed: 6);
        Assert.That(Count(roster, 28), Is.EqualTo(200).Within(6), "the whole healer share");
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
}
