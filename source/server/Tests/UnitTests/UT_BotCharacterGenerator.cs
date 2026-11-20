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
        // Owner 2026-11-20: the Spiritmaster and the Runemaster also count as attackers: the control share (140) and, beyond it, a part of the
        // attackers with the Berserker, the Savage and the Warrior. Simulated outside the repository (30 rosters of 1,120): each of the five
        // attacking classes ends near 110 (200 rosters: Spiritmaster and Runemaster together 191 to 265, mean 221; Berserker and Savage 85 to 137
        // each, mean 110, a standard deviation of 10, because the ties are settled at random).
        int casters = Count(roster, 27) + Count(roster, 29);
        Assert.That(casters, Is.InRange(180, 270), "control and attackers: Spiritmaster and Runemaster");
        Assert.That(Count(roster, 31), Is.InRange(75, 145), "attackers: the Berserker");
        Assert.That(Count(roster, 32), Is.InRange(75, 145), "attackers: the Savage");
        Assert.That(Count(roster, 24), Is.EqualTo(140).Within(8), "speed: Skald");
        Assert.That(Count(roster, 21), Is.EqualTo(70).Within(8), "tank: the Thane's half");
        Assert.That(Count(roster, 22), Is.GreaterThan(70 + 40), "the Warriors' half of the tanks and Warriors as attackers");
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
    public void ARealmWithNoFriarKeepsThePlainHealerShare()
    {
        // Midgard: Healer and Shaman are the healers, 2/8 of the roster, no split between them.
        Dictionary<int, int> roster = Grow(Midgard, new Dictionary<int, int>(), 800, seed: 4);
        int healers = Count(roster, 26) + Count(roster, 28);
        Assert.That(healers, Is.EqualTo(200).Within(4));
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
