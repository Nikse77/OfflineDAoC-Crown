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

    [Test]
    public void AnEmptyListStaysEmpty() =>
        Assert.That(AutonomousPetTargeting.WithoutPetsWhenPlayersPresent(System.Array.Empty<string>(), IsPet), Is.Empty);
}
