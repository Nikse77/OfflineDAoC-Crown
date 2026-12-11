using DOL.GS.Scripts;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-11 (dragon raid, C6): what the Dragon Raid Herald says.</summary>
    [TestFixture]
    public class UT_DragonRaidHerald
    {
        [Test]
        public void AnotherRealmHearsNothing() => Assert.That(DragonRaidHerald.Greeting(false, true), Is.Null);

        [Test]
        public void OnlyTheHighKingMayCall() =>
            Assert.That(DragonRaidHerald.Greeting(true, false), Is.EqualTo("Only the High King may call a dragon raid."));

        [Test]
        public void TheHighKingIsOfferedALivingDragon() =>
            Assert.That(DragonRaidHerald.Offer("Cuuldurach", true),
                Is.EqualTo("[Cuuldurach] awaits in its lair. Shall our army hunt it, my liege?\n\n[Call the raid on Cuuldurach]"));

        [Test]
        public void ADeadDragonCannotBeHunted() =>
            Assert.That(DragonRaidHerald.Offer("Golestandt", false), Is.EqualTo("Golestandt is not in its lair. No raid can be called now."));

        [TestCase("Call the raid on Gjalpinulva", true, true)]
        [TestCase("Gjalpinulva", true, false)]
        [TestCase("Cuuldurach", false, false)]
        [TestCase("", false, false)]
        public void AClickIsReadAgainstTheRealmsDragon(string text, bool ours, bool confirmed) =>
            Assert.That(DragonRaidHerald.ReadChoice(text, "Gjalpinulva"), Is.EqualTo((ours, confirmed)));
    }
}
