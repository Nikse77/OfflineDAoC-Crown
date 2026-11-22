using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Owner 2026-11-20: three Shaman builds, a third each, all with Augmentation 22 or more and Mending 33 or more, spending the whole
/// 1,494 points at most (a line at level n costs n (n + 1) / 2 - 1).
/// Owner 2026-11-22: the RvR build is the Controller Shaman, Augmentation 39 / Subterranean 37 / Mending 4.
/// </summary>
[TestFixture]
public class UT_ShamanSpec
{
    private const int Budget = 1_494;

    // Owner 2026-11-22: the minimums belonged to the three older builds, kept for the bots already saved with them. New Shamans
    // take the Controller build and are checked by TheControllerShamanHasOneBuild.
    private const uint LegacyMinimumAugmentation = 22, LegacyMinimumMending = 33;

    private static int Cost(uint level) => (int)(level * (level + 1) / 2) - 1;

    private static int Points(BotSpec spec) => spec.SpecLines.Sum(line => Cost(line.SpecCap));

    private static uint Cap(BotSpec spec, string line) => spec.SpecLines.Single(l => l.Spec == line).SpecCap;

    [TestCase(eSpecType.SubtShaman)]
    [TestCase(eSpecType.AugShaman)]
    [TestCase(eSpecType.MendShaman)]
    [TestCase(eSpecType.None)]
    public void EveryShamanBuildKeepsTheMinimumsAndStaysInTheBudget(eSpecType type)
    {
        for (int roll = 0; roll < 400; roll++)
        {
            var spec = new ShamanBotSpec(type);
            Assert.That(Cap(spec, Specs.Augmentation), Is.GreaterThanOrEqualTo(LegacyMinimumAugmentation), $"{spec.SpecType}: Augmentation");
            Assert.That(Cap(spec, Specs.Mending), Is.GreaterThanOrEqualTo(LegacyMinimumMending), $"{spec.SpecType}: Mending");
            Assert.That(Points(spec), Is.LessThanOrEqualTo(Budget), $"{spec.SpecType}: the points spent");
            Assert.That(Points(spec), Is.GreaterThanOrEqualTo(Budget - 20), $"{spec.SpecType}: the budget is used");
        }
    }

    [Test]
    public void TheThreeBuildsAreTheOnesTheOwnerChose()
    {
        var subterranean = new ShamanBotSpec(eSpecType.SubtShaman);
        Assert.That((Cap(subterranean, Specs.Mending), Cap(subterranean, Specs.Augmentation), Cap(subterranean, Specs.Subterranean)), Is.EqualTo((33u, 22u, 36u)));
        var augmentation = new ShamanBotSpec(eSpecType.AugShaman);
        Assert.That((Cap(augmentation, Specs.Mending), Cap(augmentation, Specs.Augmentation), Cap(augmentation, Specs.Subterranean)), Is.EqualTo((33u, 32u, 28u)));
        var mending = new ShamanBotSpec(eSpecType.MendShaman);
        Assert.That((Cap(mending, Specs.Mending), Cap(mending, Specs.Augmentation), Cap(mending, Specs.Subterranean)), Is.EqualTo((42u, 22u, 25u)));
    }

    [Test]
    public void TheControllerShamanHasOneBuild()
    {
        var spec = new ShamanBotSpec(eSpecType.ControllerShaman);
        Assert.That(spec.SpecType, Is.EqualTo(eSpecType.ControllerShaman));
        Assert.That((Cap(spec, Specs.Augmentation), Cap(spec, Specs.Subterranean), Cap(spec, Specs.Mending)), Is.EqualTo((39u, 37u, 4u)));
        Assert.That(Points(spec), Is.InRange(Budget - 5, Budget));
    }

    [Test]
    public void EveryNewShamanTakesTheControllerBuild()
    {
        Assert.That(BotSpec.GetSpecializationChoices(eCharacterClass.Shaman), Is.EqualTo(new[] { eSpecType.ControllerShaman }));
        Assert.That(Enumerable.Range(1, 200).All(id =>
            BotSpec.ChoosePersistentSpecialization(eCharacterClass.Shaman, id) == eSpecType.ControllerShaman), Is.True);
    }

    [Test]
    public void WithNoFamilyEachOldBuildIsAboutAThird()
    {
        var counts = Enumerable.Range(0, 3_000).Select(_ => new ShamanBotSpec(eSpecType.None).SpecType).GroupBy(type => type)
            .ToDictionary(group => group.Key, group => group.Count());
        foreach (eSpecType type in new[] { eSpecType.SubtShaman, eSpecType.AugShaman, eSpecType.MendShaman })
            Assert.That(counts[type], Is.InRange(900, 1_100), $"{type}: 1/3 of 3,000 is 1,000");
    }

    [Test]
    public void TheThirdLineIsTrainedBelowLevel50Too()
    {
        foreach (eSpecType type in new[] { eSpecType.SubtShaman, eSpecType.AugShaman, eSpecType.MendShaman })
            Assert.That(new ShamanBotSpec(type).SpecLines.Min(line => line.levelRatio), Is.GreaterThan(0f));
    }
}
