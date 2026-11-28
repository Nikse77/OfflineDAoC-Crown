using DOL.AI.Brain;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-14: a Minstrel or a Sorcerer, whose cure of a mezz sits on a line with no heal, never cured a mezzed groupmate.</summary>
    [TestFixture]
    public class UT_MezzCureRoutine
    {
        [Test]
        public void AClassWithOnlyAMezzCureRunsTheCurePass()
        {
            Assert.Multiple(() =>
            {
                Assert.That(BotBrain.HasHealOrMezzCure(canCastHealSpells: false, hasMezzCure: true), Is.True, "no heal, a mezz cure");
                Assert.That(BotBrain.HasHealOrMezzCure(canCastHealSpells: true, hasMezzCure: false), Is.True, "a healer as before");
                Assert.That(BotBrain.HasHealOrMezzCure(canCastHealSpells: true, hasMezzCure: true), Is.True);
                Assert.That(BotBrain.HasHealOrMezzCure(canCastHealSpells: false, hasMezzCure: false), Is.False, "neither: nothing to run");
            });
        }

        [Test]
        public void AHealOrCureInProgressIsNotReplacedByAnotherCure()
        {
            Assert.Multiple(() =>
            {
                Assert.That(BotHealerStation.MayPickCure(isCastingHeal: false), Is.True, "nothing is being cast");
                Assert.That(BotHealerStation.MayPickCure(isCastingHeal: true), Is.False, "the Cleanse Mind cast must finish");
            });
        }
    }
}
