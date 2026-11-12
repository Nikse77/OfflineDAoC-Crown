using System.Linq;
using DOL.GS;
using NUnit.Framework;
using static DOL.GS.AutonomousRvrRoster;

namespace DOL.UnitTests;

[TestFixture]
public class UT_AlbionHealerPlaces
{
    private static readonly Role A = Role.Attacker;
    private static readonly Role Cleric = RolesOf(eCharacterClass.Cleric);
    private static readonly Role Friar = RolesOf(eCharacterClass.Friar);

    // leaderIsCleric, leaderIsFriar, availableClerics, availableFriars, healerPlaces, slots -> clerics, friars to take
    [TestCase(false, false, 1, 1, 2, 2, 1, 1, TestName = "1. no healer leader: a Cleric and a Friar")]
    [TestCase(false, false, 3, 1, 2, 2, 1, 1, TestName = "1. a Cleric and a Friar even with more Clerics about")]
    [TestCase(false, false, 2, 0, 2, 2, 2, 0, TestName = "2. no Friar: two Clerics")]
    [TestCase(false, false, 0, 2, 2, 2, 0, 2, TestName = "3. no Cleric: two Friars")]
    [TestCase(false, false, 1, 0, 2, 2, 1, 0, TestName = "4. only one Cleric to be had: the Cleric alone")]
    [TestCase(false, false, 0, 1, 2, 2, 0, 1, TestName = "5. only one Friar to be had: the Friar alone")]
    [TestCase(false, false, 0, 0, 2, 2, 0, 0, TestName = "no healer at all: none")]
    [TestCase(true, false, 0, 1, 2, 1, 0, 1, TestName = "a Cleric leader takes a Friar")]
    [TestCase(true, false, 1, 0, 2, 1, 1, 0, TestName = "a Cleric leader with no Friar takes a Cleric")]
    [TestCase(true, false, 2, 0, 2, 1, 1, 0, TestName = "a Cleric leader takes one Cleric, not two")]
    [TestCase(true, false, 0, 0, 2, 1, 0, 0, TestName = "a Cleric leader alone stays alone")]
    [TestCase(false, true, 1, 1, 2, 1, 1, 0, TestName = "a Friar leader takes a Cleric before a Friar")]
    [TestCase(false, true, 0, 1, 2, 1, 0, 1, TestName = "a Friar leader with no Cleric takes a Friar")]
    [TestCase(false, true, 0, 0, 2, 1, 0, 0, TestName = "a Friar leader alone stays alone")]
    [TestCase(false, false, 1, 1, 2, 1, 1, 0, TestName = "one place left of two: the Cleric")]
    [TestCase(false, false, 1, 1, 1, 1, 1, 0, TestName = "a single healer place: a Cleric first")]
    [TestCase(false, false, 0, 1, 1, 1, 0, 1, TestName = "a single healer place: a Friar when there is no Cleric")]
    [TestCase(false, false, 2, 2, 2, 0, 0, 0, TestName = "no slot left: none")]
    public void TheHealerPlacesFollowTheOwnersOrder(bool leaderCleric, bool leaderFriar, int clerics, int friars, int places, int slots,
        int expectedClerics, int expectedFriars) =>
        Assert.That(AlbionHealerPlan(leaderCleric, leaderFriar, clerics, friars, places, slots), Is.EqualTo((expectedClerics, expectedFriars)));

    [Test]
    public void TheClericAndFriarKeepTheHealerRole()
    {
        Assert.That(Cleric, Is.EqualTo(Role.Healer | Role.Cleric));
        Assert.That(Friar, Is.EqualTo(Role.Healer | Role.Friar));
    }

    [Test]
    public void ASelectionOfAParty_TakesAClericAndOneFriarWhenBothAreAround()
    {
        Role[] pool = [A, A, Friar, Friar, Cleric, A, A, A];
        int[] picks = Select(A, pool, 7);
        Assert.That(picks, Does.Contain(4), "the Cleric");
        Assert.That(picks.Count(index => pool[index].HasFlag(Role.Friar)), Is.EqualTo(1), "one Friar, not two");
        Assert.That(picks, Has.Length.EqualTo(7));
    }

    [Test]
    public void AFriarLeaderGetsTheClericAsItsSecondHealer()
    {
        Role[] pool = [A, Friar, Cleric, A, A];
        int[] picks = Select(Friar, pool, 3);
        Assert.That(picks, Does.Contain(2), "the Cleric");
        Assert.That(picks, Does.Not.Contain(1), "not the Friar");
    }

    [Test]
    public void WithNoClericTwoFriarsAreAccepted()
    {
        Role[] pool = [A, Friar, Friar, A];
        int[] picks = Select(A, pool, 3);
        Assert.That(picks, Is.SupersetOf(new[] { 1, 2 }));
    }

    [Test]
    public void AnotherRealmsPoolIsNotChanged()
    {
        // Healer classes of the other realms carry no Cleric/Friar marker: the old selection runs.
        Role[] pool = [A, Role.Healer, Role.Healer, Role.Speed];
        Assert.That(Select(A, pool, 2), Is.EqualTo(new[] { 1, 2 }));
    }
}
