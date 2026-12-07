using DOL.GS;
using DOL.GS.Scripts;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-07 (relic raid, C7): what the Relic Raid Herald says.</summary>
    [TestFixture]
    public class UT_RelicRaidHerald
    {
        [Test]
        public void AnotherRealmHearsNothing() => Assert.That(RelicRaidHerald.Greeting(false, true), Is.Null);

        [Test]
        public void OnlyTheHighKingMayCall() =>
            Assert.That(RelicRaidHerald.Greeting(true, false), Is.EqualTo("Only the High King may call a relic raid."));

        [Test]
        public void ATakeableRelicIsClickable() =>
            Assert.That(RelicRaidHerald.RelicLine("Scabbard of Excalibur", eRelicType.Strength, true, null),
                Is.EqualTo("[Scabbard of Excalibur] - Strength - takeable"));

        [Test]
        public void AnotherSaysWhyNot() =>
            Assert.That(RelicRaidHerald.RelicLine("Merlin's Staff", eRelicType.Magic, false, "Your Magic relic is not at home."),
                Is.EqualTo("[Merlin's Staff] - Magic - not takeable: Your Magic relic is not at home."));
    }
}
