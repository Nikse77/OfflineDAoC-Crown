using System.Linq;
using NUnit.Framework;
using static DOL.GS.AutonomousRvrRoster;

namespace DOL.GS.Tests;

[TestFixture]
public sealed class UT_AutonomousRvrRoster
{
    private const Role A = Role.Attacker, S = Role.Speed, H = Role.Healer, C = Role.Control, T = Role.Tank;

    [Test]
    public void AnEightAsksForTwoHealersOneSpeedOneControlAndOneTank()
    {
        var needs = Requirements(8).ToDictionary(need => need.Role, need => need.Count);
        Assert.That(needs, Is.EqualTo(new System.Collections.Generic.Dictionary<Role, int>
            { [Role.Healer] = 2, [Role.Speed] = 1, [Role.Control] = 1, [Role.Tank] = 1 }));
    }

    [Test]
    public void ASmallerPartyDropsTankThenControlThenSpeedThenHealers()
    {
        Assert.That(Requirements(4).Select(need => need.Role), Is.EquivalentTo(new[] { Role.Healer, Role.Speed, Role.Control }));
        Assert.That(Requirements(3).Select(need => need.Role), Is.EquivalentTo(new[] { Role.Healer, Role.Speed }));
        Assert.That(Requirements(2).Select(need => need.Role), Is.EquivalentTo(new[] { Role.Healer }));
        Assert.That(Requirements(2).Single().Count, Is.EqualTo(2));
        Assert.That(Requirements(1).Single().Count, Is.EqualTo(1));
    }

    [Test]
    public void TheRolesAreFoundAmongManyAttackers()
    {
        // Leader is an attacker; the pool is eight attackers, then a speed, two healers, a control and a tank.
        Role[] pool = [A, A, A, A, A, A, A, A, S, H, H, C, T];
        int[] picks = Select(A, pool, 7);
        Assert.That(picks, Has.Length.EqualTo(7));
        Assert.That(picks.Select(index => pool[index]), Is.SupersetOf(new[] { S, H, H, C, T }));
    }

    [Test]
    public void AnEightLeavesTheAttackersBeyondItsShareToTheNextParty()
    {
        // Owner 2026-11-16: attackers are 4 of the 14 free bots, so a party of eight takes its share (the leader and two more) and fills
        // the rest with support; the fourth stays for the next party.
        Role[] pool = [A, A, A, S | C, H | C, H | C, H, T, C, C, H, H, T];
        int[] picks = Select(A, pool, 7);
        Assert.That(picks, Has.Length.EqualTo(7));
        Assert.That(picks.Count(index => pool[index] == A) + 1, Is.EqualTo(3), "the leader and two attackers");
        // Without enough support the party still fills its places with attackers.
        Assert.That(Select(A, [A, A, A, A, A, A, A, A], 7), Has.Length.EqualTo(7));
    }

    [Test]
    public void AWarriorCanBeTheTankAndAnotherOneAnAttacker()
    {
        // Owner 2026-11-16: the Warrior tanks or attacks. With a Warrior as the tank (the leader), a second Warrior of the pool is
        // taken as an attacker, with the other attackers.
        Role warrior = RolesOf(eCharacterClass.Warrior);
        Role[] pool = [H, H, S, C, warrior, A, A, A];
        int[] picks = Select(warrior, pool, 7);
        Assert.That(picks, Has.Length.EqualTo(7));
        Assert.That(picks, Does.Contain(4), "the second Warrior, as an attacker");
        // A Warrior picked for the tank place does not count as an attacker: the party still takes its share of attackers.
        Role[] withTank = [H, H, S, C, warrior, A, A, A];
        int[] tankPicks = Select(A, withTank, 7);
        Assert.That(tankPicks, Does.Contain(4), "the Warrior, for the tank place");
        Assert.That(tankPicks.Count(index => withTank[index] == A), Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void TheTankPlaceTakesAThaneIfThereIsOneAndAWarriorOtherwise()
    {
        // Owner 2026-11-16: the Warrior can attack, so it is left for that when a Thane can tank.
        Role warrior = RolesOf(eCharacterClass.Warrior), thane = RolesOf(eCharacterClass.Thane);
        Role[] pool = [warrior, thane, H, H, S, C, A, A];
        int[] picks = Select(A, pool, 7);
        Assert.That(picks, Does.Contain(1), "the Thane tanks");
        Assert.That(picks, Does.Contain(0), "the Warrior comes as an attacker");
        // Without a Thane the Warrior is the tank.
        Role[] noThane = [warrior, H, H, S, C, A, A, A];
        Assert.That(Select(A, noThane, 7), Does.Contain(0));
        Assert.That(Select(A, [A, A, A, A, A, A, A, warrior, H, H, S, C], 7).Select(index => index), Does.Contain(7));
    }

    [Test]
    public void AtMostOneWarriorAttacksInAParty()
    {
        // Owner 2026-11-16: with the tank covered, a party takes one Warrior as an attacker and no more, to keep the balance.
        Role warrior = RolesOf(eCharacterClass.Warrior), thane = RolesOf(eCharacterClass.Thane);
        Role[] pool = [thane, warrior, warrior, warrior, H, H, S, C, A];
        int[] picks = Select(A, pool, 7);
        Assert.That(picks.Count(index => pool[index] == warrior), Is.EqualTo(1));
        Assert.That(picks, Has.Length.EqualTo(7));
        // A Warrior leader tanks; of the Warriors in the pool one attacks.
        Role[] withLeader = [H, H, S, C, warrior, warrior, warrior, A];
        int[] leaderPicks = Select(warrior, withLeader, 7);
        Assert.That(leaderPicks.Count(index => withLeader[index] == warrior), Is.EqualTo(1));
        // Nothing else to take: the party is smaller rather than a third Warrior attacking.
        Role[] onlyWarriors = [H, H, S, C, warrior, warrior, warrior];
        Assert.That(Select(warrior, onlyWarriors, 7).Count(index => onlyWarriors[index] == warrior), Is.EqualTo(1));
    }

    [Test]
    public void OneBotCoversTwoPlaces()
    {
        // A bot that is speed and control and one that heals and controls: the party needs fewer specialists.
        Role[] pool = [A, A, A, S | C, H | C, H, T, A];
        int[] picks = Select(A, pool, 7);
        Assert.That(picks.Select(index => pool[index]), Is.SupersetOf(new[] { S | C, H | C, H, T }));
        Assert.That(picks, Has.Length.EqualTo(7));
    }

    [Test]
    public void APaladinIsATankNotAHealer()
    {
        Role paladin = RolesOf(eCharacterClass.Paladin);
        Assert.That(paladin.HasFlag(Role.Tank), Is.True);
        Assert.That(paladin.HasFlag(Role.Healer), Is.False);
        Assert.That(RolesOf(eCharacterClass.Cleric).HasFlag(Role.Healer), Is.True);
        Assert.That(RolesOf(eCharacterClass.Shaman), Is.EqualTo(Role.Control | Role.Caster), "owner 2026-11-22: the Shaman fills only the control slot; Caster is its damage type");
        Assert.That(RolesOf(eCharacterClass.Healer), Is.EqualTo(Role.Healer | Role.Mender));
        Assert.That(RolesOf(eCharacterClass.Runemaster).HasFlag(Role.Control), Is.False, "owner 2026-11-22: the Runemaster is an attacker only");
        Assert.That(RolesOf(eCharacterClass.Spiritmaster).HasFlag(Role.Control), Is.True);
        // Owner 2026-11-22: the Runemaster is the caster attacker; the Spiritmaster is a controller only.
        Assert.That(RolesOf(eCharacterClass.Runemaster).HasFlag(Role.Attacker), Is.True);
        Assert.That(RolesOf(eCharacterClass.Spiritmaster), Is.EqualTo(Role.Control | Role.Caster),
            "the Spiritmaster fills only the control slot; Caster is its damage type");
        Assert.That(RolesOf(eCharacterClass.Sorcerer).HasFlag(Role.Attacker), Is.False, "Albion and Hibernia control stay control only");
        Assert.That(RolesOf(eCharacterClass.Enchanter).HasFlag(Role.Attacker), Is.False);
        Assert.That(RolesOf(eCharacterClass.Bard), Is.EqualTo(Role.Speed), "the Bard is Hibernia's Minstrel: speed only");
        Assert.That(RolesOf(eCharacterClass.Skald), Is.EqualTo(Role.Speed), "the Skald is Midgard's Minstrel: speed only");
    }

    [Test]
    public void HiberniaIsTreatedLikeAlbion()
    {
        // Owner 2026-11-16: the Druid is the Cleric, the Warden the Friar, the Bard the Minstrel.
        Assert.That(RolesOf(eCharacterClass.Druid), Is.EqualTo(Role.Healer | Role.MainHealer));
        Assert.That(RolesOf(eCharacterClass.Warden), Is.EqualTo(Role.Healer | Role.SecondHealer));
        Assert.That(RolesOf(eCharacterClass.Bard), Is.EqualTo(RolesOf(eCharacterClass.Minstrel)));
        Assert.That(RolesOf(eCharacterClass.Enchanter).HasFlag(Role.Control), Is.True);
        Assert.That(RolesOf(eCharacterClass.Mentalist).HasFlag(Role.Control), Is.True);
        // A Hibernian party takes a Druid and a Warden for its two healer places, as an Albion one a Cleric and a Friar.
        Role druid = RolesOf(eCharacterClass.Druid), warden = RolesOf(eCharacterClass.Warden);
        Role[] pool = [A, druid, druid, warden, A, S, C, T];
        int[] picks = Select(A, pool, 7);
        Assert.That(picks.Select(index => pool[index]), Is.SupersetOf(new[] { druid, warden }));
        Assert.That(picks.Select(index => pool[index]).Count(role => role == druid), Is.EqualTo(1));
    }

    [Test]
    public void AFriarIsAHealerAndAlbionControlIsTheSorcererAndTheTheurgist()
    {
        // Owner 2026-11-11: the Friar heals (it was an attacker since 2026-10-28). Only a healer: not control, not a tank.
        Assert.That(RolesOf(eCharacterClass.Friar), Is.EqualTo(Role.Healer | Role.SecondHealer));
        Assert.That(RolesOf(eCharacterClass.Friar).HasFlag(Role.Attacker), Is.False);
        Assert.That(RolesOf(eCharacterClass.Bonedancer), Is.EqualTo(Role.Attacker | Role.Caster));
        Assert.That(RolesOf(eCharacterClass.Sorcerer).HasFlag(Role.Control), Is.True);
        Assert.That(RolesOf(eCharacterClass.Theurgist).HasFlag(Role.Control), Is.True);
        Assert.That(RolesOf(eCharacterClass.Wizard).HasFlag(Role.Control), Is.False);
        Assert.That(RolesOf(eCharacterClass.Cabalist).HasFlag(Role.Control), Is.False);
        Assert.That(RolesOf(eCharacterClass.Minstrel), Is.EqualTo(Role.Speed));
    }

    [Test]
    public void AlbionTanksWithThePaladinAlone()
    {
        Assert.That(RolesOf(eCharacterClass.Paladin), Is.EqualTo(Role.Tank | Role.Melee));
        Assert.That(RolesOf(eCharacterClass.Reaver), Is.EqualTo(Role.Attacker | Role.Melee));
        Assert.That(RolesOf(eCharacterClass.Armsman), Is.EqualTo(Role.Attacker | Role.Melee));
        Assert.That(RolesOf(eCharacterClass.Warrior), Is.EqualTo(Role.Tank | Role.Attacker | Role.Melee), "the Warrior tanks and attacks");
        Assert.That(RolesOf(eCharacterClass.Hero), Is.EqualTo(Role.Tank | Role.Melee));
        Assert.That(RolesOf(eCharacterClass.Champion), Is.EqualTo(Role.Tank | Role.Melee));
        Assert.That(RolesOf(eCharacterClass.Thane), Is.EqualTo(Role.Tank | Role.Melee));
    }

    [Test]
    public void AMissingRoleStillFormsTheParty()
    {
        Role[] pool = [A, A, A, A, A, A, T];
        int[] picks = Select(A, pool, 7);
        Assert.That(picks, Has.Length.EqualTo(6).Or.Length.EqualTo(7));
        Assert.That(picks, Is.Unique);
        Assert.That(picks.Select(index => pool[index]), Does.Contain(T));
    }

    [Test]
    public void AFriarCanFillAHealerPlaceOfAnEight()
    {
        // Owner 2026-11-11: leader and pool are attackers but for a Cleric, a Friar, a speed, a control and a tank.
        Role friar = RolesOf(eCharacterClass.Friar), cleric = RolesOf(eCharacterClass.Cleric);
        Role[] pool = [A, A, A, A, A, A, cleric, friar, S, C, T];
        int[] picks = Select(A, pool, 7);
        Assert.That(picks.Select(index => pool[index]), Is.SupersetOf(new[] { friar, cleric, S, C, T }));
        Assert.That(picks, Has.Length.EqualTo(7));
    }

    [Test]
    public void AThreeTakesTwoHealersBeforeTheSpeed()
    {
        Role[] pool = [A, H, H, S];
        Assert.That(Select(A, pool, 2), Is.EqualTo(new[] { 1, 2 }));
    }

    [Test]
    public void TheLeaderCountsTowardsThePlaces()
    {
        // The leader is the healer: only one more healer is asked for.
        Role[] pool = [A, A, H, S, C, T, A, A];
        int[] picks = Select(H, pool, 7);
        Assert.That(picks.Select(index => pool[index]).Count(role => role == H), Is.EqualTo(1));
        Assert.That(picks.Select(index => pool[index]), Is.SupersetOf(new[] { H, S, C, T }));
    }

    [Test]
    public void AnEmptyPoolOrZeroCountPicksNobody()
    {
        Assert.That(Select(A, [], 7), Is.Empty);
        Assert.That(Select(A, [A, H], 0), Is.Empty);
    }

    // Owner 2026-11-22: the two healer places of a Midgard party are one Mending Healer and one Aug Healer; the Shaman is a controller only.
    private const Role M = Role.Healer | Role.Mender, AM = Role.Healer | Role.Mender | Role.AugMender, SH = Role.Control | Role.Caster;

    [Test]
    public void TheTwoHealerPlacesTakeOneMendingAndOneAugHealer()
    {
        Assert.That(MidgardHealerPlan(true, false, 10, 10, 2, 1, 4), Is.EqualTo((0, 1)), "plenty of Healers: the Aug Healer next to the Mending leader");
        Assert.That(MidgardHealerPlan(true, false, 0, 0, 2, 1, 4), Is.EqualTo((0, 0)), "no Healers left: the place stays uncovered");
        Assert.That(MidgardHealerPlan(false, true, 2, 0, 2, 1, 1), Is.EqualTo((1, 0)), "a Healer next to the Aug leader");
    }

    [Test]
    public void AMidgardPartyWithNoHealerLeftLeavesTheHealerPlaceUncovered()
    {
        Assert.That(MidgardHealerPlan(false, false, 0, 0, 2, 2, 3), Is.EqualTo((0, 0)));
        Assert.That(MidgardHealerPlan(false, false, 5, 5, 0, 0, 3), Is.EqualTo((0, 0)), "no healer places");
    }

    [Test]
    public void AShamanTakesTheControlPlaceNotTheHealerPlace()
    {
        Role[] pool = [SH, SH, A, A, A, A, A, A, A, A, A, S, C, T];
        int[] chosen = Select(M, pool, 7, eRealm.Midgard);
        Assert.That(SH.HasFlag(Role.Healer), Is.False, "the Shaman is not a healer");
        Assert.That(chosen.Count(index => pool[index] == SH), Is.GreaterThanOrEqualTo(1), "a Shaman takes a control place");
        Assert.That(chosen.Count(index => pool[index].HasFlag(Role.Control)), Is.EqualTo(2), "two controllers");
        Assert.That(chosen.Count(index => pool[index].HasFlag(Role.Healer)), Is.EqualTo(0), "nobody fills the empty healer place");
    }

    [Test]
    public void AShamanLeaderLeavesBothHealerPlacesToTheHealers()
    {
        Role[] pool = [M, M, A, A, A, A, A, A, A, A, A, S, C, T];
        int[] chosen = Select(SH, pool, 7, eRealm.Midgard);
        Assert.That(chosen.Count(index => pool[index].HasFlag(Role.Mender)), Is.EqualTo(2));
    }

    [Test]
    public void AMidgardEightAsksForTwoHealersTwoControlsOneSpeedAndOneTank()
    {
        var needs = Requirements(8, eRealm.Midgard).ToDictionary(need => need.Role, need => need.Count);
        Assert.That(needs, Is.EqualTo(new System.Collections.Generic.Dictionary<Role, int>
            { [Role.Healer] = 2, [Role.Speed] = 1, [Role.Control] = 2, [Role.Tank] = 1 }));
    }

    [Test]
    public void AMidgardEightTakesTwoHealersTwoControlsOneCasterAndOneMelee()
    {
        Role[] pool = [AM, S, C, C, T, Cas, Cas, Mel, Mel];
        int[] picks = Select(M, pool, 7, eRealm.Midgard);
        Assert.That(picks, Has.Length.EqualTo(7));
        Assert.That(picks.Select(index => pool[index]), Is.SupersetOf(new[] { AM, S, C, C, T, Cas, Mel }));
        Assert.That(picks.Count(index => pool[index].HasFlag(Role.Mender)), Is.EqualTo(1), "the leader is the other Healer");
    }

    // Owner 2026-11-21: the three attacker places of a party are two melee and one caster.
    private const Role Mel = Role.Attacker | Role.Melee, Cas = Role.Attacker | Role.Caster;

    [Test]
    public void EveryClassKnowsHowItFights()
    {
        Assert.That(RolesOf(eCharacterClass.Warrior).HasFlag(Role.Melee), Is.True);
        Assert.That(RolesOf(eCharacterClass.Berserker), Is.EqualTo(Role.Attacker | Role.Melee));
        Assert.That(RolesOf(eCharacterClass.Reaver), Is.EqualTo(Role.Attacker | Role.Melee));
        Assert.That(RolesOf(eCharacterClass.Valewalker), Is.EqualTo(Role.Attacker | Role.Melee));
        Assert.That(RolesOf(eCharacterClass.Wizard), Is.EqualTo(Role.Attacker | Role.Caster));
        Assert.That(RolesOf(eCharacterClass.Eldritch), Is.EqualTo(Role.Attacker | Role.Caster));
        Assert.That(RolesOf(eCharacterClass.Spiritmaster), Is.EqualTo(Role.Control | Role.Caster), "owner 2026-11-22: the Spiritmaster fills only the control slot; Caster is its damage type");
        Assert.That(RolesOf(eCharacterClass.Shaman), Is.EqualTo(Role.Control | Role.Caster), "owner 2026-11-22: the Shaman fills only the control slot; Caster is its damage type");
        Assert.That(RolesOf(eCharacterClass.Hunter).HasFlag(Role.Melee) || RolesOf(eCharacterClass.Hunter).HasFlag(Role.Caster), Is.False,
            "the stealth classes are neither: they go alone");
    }

    [Test]
    public void TheThreeAttackerPlacesAreTwoMeleeAndOneCaster()
    {
        Role[] pool = [H, S, C, T, Mel, Mel, Mel, Mel, Cas, Cas, Cas, Cas];
        int[] picks = Select(H, pool, 7);
        Assert.That(picks, Has.Length.EqualTo(7));
        Assert.That(picks.Count(index => pool[index] == Mel), Is.EqualTo(2));
        Assert.That(picks.Count(index => pool[index] == Cas), Is.EqualTo(1));
        // The leader counts: a melee leader leaves one melee and one caster.
        Role[] withLeader = [H, H, S, C, T, Mel, Mel, Cas, Cas, Cas];
        int[] leaderPicks = Select(Mel, withLeader, 7);
        Assert.That(leaderPicks.Count(index => withLeader[index] == Mel), Is.EqualTo(1));
        Assert.That(leaderPicks.Count(index => withLeader[index] == Cas), Is.EqualTo(1));
    }

    [Test]
    public void ASpiritmasterInTheControlPlaceIsNotTheCasterAttacker()
    {
        Role spirit = RolesOf(eCharacterClass.Spiritmaster);
        Role[] pool = [H, S, spirit, T, Mel, Mel, Mel, Mel, Cas, Cas, Cas, Cas];
        int[] picks = Select(H, pool, 7);
        Assert.That(picks, Does.Contain(2), "the Spiritmaster takes the control place");
        Assert.That(picks.Count(index => pool[index] == Cas), Is.EqualTo(1), "and a caster still attacks");
        Assert.That(picks.Count(index => pool[index] == Mel), Is.EqualTo(2));
    }

    [Test]
    public void WithNoCasterLeftThePartyTakesTheMeleeItCan()
    {
        Role[] pool = [H, S, C, T, Mel, Mel, Mel, Mel];
        int[] picks = Select(H, pool, 7);
        Assert.That(picks, Has.Length.EqualTo(7));
        Assert.That(picks.Count(index => pool[index] == Mel), Is.EqualTo(3));
    }

    // Owner 2026-11-22: a stealth class (the Minstrel excluded) can fill one attacker place, last and only when no other member
    // can fill it. The Minstrel is a normal speed member.
    [Test]
    public void AStealthClassIsAnAttackerWithTheStealthFlagAndTheMinstrelIsSpeedOnly()
    {
        Assert.That(RolesOf(eCharacterClass.Scout), Is.EqualTo(Role.Attacker | Role.Stealth));
        Assert.That(RolesOf(eCharacterClass.Infiltrator).HasFlag(Role.Stealth), Is.True);
        Assert.That(RolesOf(eCharacterClass.Shadowblade).HasFlag(Role.Stealth), Is.True);
        Assert.That(RolesOf(eCharacterClass.Hunter).HasFlag(Role.Stealth), Is.True);
        Assert.That(RolesOf(eCharacterClass.Nightshade).HasFlag(Role.Stealth), Is.True);
        Assert.That(RolesOf(eCharacterClass.Ranger).HasFlag(Role.Stealth), Is.True);
        Assert.That(RolesOf(eCharacterClass.Minstrel), Is.EqualTo(Role.Speed));
    }

    [Test]
    public void AtMostOneStealthFillsTheLastAttackerPlace()
    {
        Role scout = RolesOf(eCharacterClass.Scout);
        Role[] pool = [H, H, S, C, C, T, A, scout, scout];
        int[] picks = Select(M, pool, 7, eRealm.Midgard);
        Assert.That(picks, Has.Length.EqualTo(7));
        Assert.That(picks.Count(index => pool[index].HasFlag(Role.Stealth)), Is.EqualTo(1));
        Assert.That(picks.Count(index => pool[index] == A), Is.EqualTo(1), "the other attacker comes first");
    }

    [Test]
    public void AStealthDoesNotTakeThePlaceOfAnotherAttacker()
    {
        Role scout = RolesOf(eCharacterClass.Scout);
        Role[] pool = [H, H, S, C, C, T, A, A, scout, scout];
        int[] picks = Select(M, pool, 7, eRealm.Midgard);
        Assert.That(picks.Count(index => pool[index].HasFlag(Role.Stealth)), Is.EqualTo(0));
        Assert.That(picks.Count(index => pool[index] == A), Is.EqualTo(2));
    }

    [Test]
    public void AStealthLeaderIsTheOnlyStealth()
    {
        Role scout = RolesOf(eCharacterClass.Scout);
        Role[] pool = [H, H, S, C, C, T, A, A, scout];
        int[] picks = Select(scout, pool, 7, eRealm.Midgard);
        Assert.That(picks.Count(index => pool[index].HasFlag(Role.Stealth)), Is.EqualTo(0), "the leader is the one stealth");
        Assert.That(picks.Count(index => pool[index] == A), Is.EqualTo(1));
    }

    [Test]
    public void TheSummaryCountsTheStealth()
    {
        Role scout = RolesOf(eCharacterClass.Scout);
        Assert.That(Summary(new[] { scout, RolesOf(eCharacterClass.Healer), RolesOf(eCharacterClass.Healer) }), Does.Contain("stealth=1"));
        Assert.That(Summary(new[] { RolesOf(eCharacterClass.Minstrel) }), Does.Contain("stealth=0"));
    }

    [Test]
    public void ATankClassNeverFillsAControlOrSpeedPlace()
    {
        Role paladin = RolesOf(eCharacterClass.Paladin);
        Role[] pool = [H, H, C, T, paladin, A, A, A, A, A];
        int[] picks = Select(M, pool, 7, eRealm.Albion);
        Assert.That(picks.Count(index => pool[index] == paladin), Is.EqualTo(0), "the tank class does not cover the free speed place");
        Assert.That(picks.Count(index => pool[index] == T), Is.EqualTo(1), "the tank place takes the tank");
        Assert.That(picks.Count(index => pool[index] == A), Is.GreaterThanOrEqualTo(1));
    }
}
