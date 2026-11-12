using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_TrainerRank
{
    // prefersCapital, masterTrainer, sameRegion, inCapital -> rank
    [TestCase(true, true, true, false, 0, TestName = "a Master Trainer in the bot's own region (the border keep) comes first")]
    [TestCase(true, true, true, true, 0, TestName = "in the capital itself the Master Trainer is still first")]
    [TestCase(true, false, true, false, 2, TestName = "a class trainer in the same region is no better than any other")]
    [TestCase(true, true, false, true, 1, TestName = "the capital's Master Trainer comes next, from a distance")]
    [TestCase(true, true, false, false, 2, TestName = "a Master Trainer elsewhere is the last choice")]
    [TestCase(true, false, false, false, 2, TestName = "so is a far class trainer")]
    [TestCase(false, true, true, false, 2, TestName = "a bot below level 50 keeps the old order")]
    [TestCase(false, true, false, true, 2, TestName = "and the capital has no priority for it")]
    public void TheLevelFiftyBotTrainsAtTheNearestMasterTrainerFirst(bool prefersCapital, bool master, bool sameRegion, bool inCapital, int expected) =>
        Assert.That(AutonomousWorldBotController.TrainerRank(prefersCapital, master, sameRegion, inCapital), Is.EqualTo(expected));
}
