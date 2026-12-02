using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-02: a ram always fights with a full crew. The virtual count - riders plus friendly bots within 300
    /// units - never filled (a night of sieges ran at 0-3 of 12 places), so the count was removed. These are the numbers
    /// a deployed ram now produces.
    /// Owner 2026-12-02: bot rams in the frontier use four places; player rams and battleground bot rams keep the full crew.
    /// </summary>
    [TestFixture]
    public class UT_SiegeRamFullCrew
    {
        [Test]
        public void AHeavyRamAtFullCrewHitsForItsIntendedDamage()
        {
            Assert.That(GameSiegeRam.DamageFor(3, GameSiegeRam.MaxPassengersFor(3)), Is.EqualTo(1400));
            Assert.That(GameSiegeRam.ReloadDelay(3, GameSiegeRam.MaxPassengersFor(3)), Is.EqualTo(8000));
        }

        [Test]
        public void OnlyAFrontierBotRamUsesFourCrewPlaces()
        {
            Assert.That(GameSiegeRam.CrewFor(3, bot: true, frontier: true), Is.EqualTo(4));
            Assert.That(GameSiegeRam.CrewFor(3, bot: true, frontier: false), Is.EqualTo(12));
            Assert.That(GameSiegeRam.CrewFor(3, bot: false, frontier: true), Is.EqualTo(12));
            Assert.That(GameSiegeRam.CrewFor(3, bot: false, frontier: false), Is.EqualTo(12));
            Assert.That(GameSiegeRam.CrewFor(0, bot: true, frontier: true), Is.EqualTo(2), "never above the ram's places");
        }

        [Test]
        public void AFrontierBotRamHitsForSixHundredAtTheLowerCrewReload()
        {
            Assert.That(GameSiegeRam.DamageFor(3, GameSiegeRam.FrontierBotCrew), Is.EqualTo(600));
            Assert.That(GameSiegeRam.ReloadDelay(3, GameSiegeRam.FrontierBotCrew), Is.EqualTo(14667));
        }

        [Test]
        public void AMediumRamAtFullCrewHitsForItsIntendedDamage()
        {
            Assert.That(GameSiegeRam.DamageFor(2, 8), Is.EqualTo(750));
            Assert.That(GameSiegeRam.ReloadDelay(2, 8), Is.EqualTo(6000));
        }

        [Test]
        public void TheSoloCrewNumbersStayAsTheyWere()
        {
            Assert.That(GameSiegeRam.DamageFor(2, 1), Is.EqualTo(225));
            Assert.That(GameSiegeRam.ReloadDelay(2, 1), Is.EqualTo(14750));
        }
    }
}
