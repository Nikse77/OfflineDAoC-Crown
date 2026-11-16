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

    [TestCase(false, true, true, TestName = "a player's or bot's ordinary pet is a pet")]
    [TestCase(true, true, false, TestName = "a necromancer's servant is targeted like a bot of another realm")]
    [TestCase(false, false, false, TestName = "a monster's pet is not a player's pet")]
    public void OnlyAnOrdinaryPlayerPetIsAPet(bool necromancerServant, bool ownerIsPlayerLike, bool expected) =>
        Assert.That(AutonomousPetTargeting.IsTargetedAsPet(necromancerServant, ownerIsPlayerLike), Is.EqualTo(expected));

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
}
