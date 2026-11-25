using System.Linq;
using DOL.AI.Brain;
using NUnit.Framework;

namespace DOL.GS.Tests;

[TestFixture]
public sealed class UT_AutonomousPetTargeting
{
    private static bool IsPet(string name) => name.EndsWith("-pet");

    [Test]
    public void PetsAreDroppedWhenAPlayerIsInView()
    {
        var kept = AutonomousPetTargeting.WithoutPetsWhenPlayersPresent(new[] { "a-pet", "Bob", "b-pet", "Carl" }, IsPet);
        Assert.That(kept, Is.EqualTo(new[] { "Bob", "Carl" }));
    }

    [Test]
    public void PetsAreKeptWhenNoPlayerIsLeft()
    {
        var kept = AutonomousPetTargeting.WithoutPetsWhenPlayersPresent(new[] { "a-pet", "b-pet" }, IsPet);
        Assert.That(kept, Is.EqualTo(new[] { "a-pet", "b-pet" }));
    }

    [TestCase(true, true, true, true, true, TestName = "a pet on a healer of the group, in reach, is controlled")]
    [TestCase(false, true, true, true, false, TestName = "the necromancer's servant is not a pet to control")]
    [TestCase(true, false, true, true, false, TestName = "the victim is not a healer")]
    [TestCase(true, true, false, true, false, TestName = "the victim is not in the group")]
    [TestCase(true, true, true, false, false, TestName = "the pet is farther than two thousand from the healer")]
    public void APetOnAHealerIsControlledOnlyInReachAndInTheGroup(bool petIsIgnorable, bool victimIsHealer, bool groupMember,
        bool withinRadius, bool expected) =>
        Assert.That(AutonomousPetTargeting.HarassesHealer(petIsIgnorable, victimIsHealer, groupMember, withinRadius), Is.EqualTo(expected));

    [TestCase(true, true, eRealm.Hibernia, true, eRealm.Albion, true, TestName = "a living bot of another realm turns on the necromancer")]
    [TestCase(false, true, eRealm.Hibernia, true, eRealm.Albion, false, TestName = "a player is left to choose for itself")]
    [TestCase(true, false, eRealm.Hibernia, true, eRealm.Albion, false, TestName = "a dead bot turns on nobody")]
    [TestCase(true, true, eRealm.Albion, true, eRealm.Albion, false, TestName = "a bot of the necromancer's own realm does not")]
    [TestCase(true, true, eRealm.Hibernia, false, eRealm.Albion, false, TestName = "a dead necromancer is not a target")]
    [TestCase(true, true, eRealm.Hibernia, true, eRealm.None, false, TestName = "an ownerless realm is not a target")]
    public void OnlyALivingBotOfAnotherRealmTurnsOnTheNecromancer(bool hunterIsBot, bool hunterAlive, eRealm hunterRealm, bool ownerAlive, eRealm ownerRealm, bool expected) =>
        Assert.That(AutonomousPetTargeting.TurnsOnOwner(hunterIsBot, hunterAlive, hunterRealm, ownerAlive, ownerRealm), Is.EqualTo(expected));

    [Test]
    public void AnEmptyListStaysEmpty() =>
        Assert.That(AutonomousPetTargeting.WithoutPetsWhenPlayersPresent(System.Array.Empty<string>(), IsPet), Is.Empty);

    [TestCase(true, true, true, false, false, TestName = "a bot with a controlled brain is not a pet")]
    [TestCase(true, true, false, false, true, TestName = "a real controlled pet is a pet")]
    [TestCase(true, true, false, true, false, TestName = "the necromancer's servant is not a pet")]
    [TestCase(false, true, false, false, false, TestName = "a player is not a pet")]
    [TestCase(true, false, false, false, false, TestName = "an NPC without a controlled brain is not a pet")]
    public void OnlyARealControlledPetIsAPet(bool isGameNpc, bool hasControlledBrain, bool isBot,
        bool isNecromancerServant, bool expected) =>
        Assert.That(AutonomousPetTargeting.IsPet(isGameNpc, hasControlledBrain, isBot, isNecromancerServant),
            Is.EqualTo(expected));
}
