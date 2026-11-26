using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-26: a battleground bot keeps the teleporter it chose unless another is clearly closer.</summary>
    [TestFixture]
    public class UT_BattlegroundPorterChoice
    {
        [TestCase(57_097f, 57_186f, true)]   // 89 units farther: keep the chosen porter
        [TestCase(57_097f, 56_500f, true)]   // 597 closer: still keep
        [TestCase(57_097f, 52_098f, true)]   // 4,999 closer: still keep
        [TestCase(57_097f, 52_097f, false)]  // 5,000 closer: switch
        [TestCase(57_097f, 51_000f, false)]  // 6,097 closer: switch
        public void KeepsTheChosenTeleporterUnlessAnotherIsAtLeastFiveThousandCloser(float chosen, float candidate, bool expected) =>
            Assert.That(AutonomousWorldBotController.KeepsChosenPorter(chosen, candidate), Is.EqualTo(expected));
    }
}
