using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Owner 2026-11-22: the Healer has two builds, Mending 45 / Augmentation 28 / Pacification 10 and Mending 33 / Augmentation 42 /
/// Pacification 7. A line at level n costs n (n + 1) / 2 - 1 of the 1,494 points of a Healer.
/// </summary>
[TestFixture]
public class UT_HealerSpec
{
    private const int Budget = 1_494;

    private static int Cost(uint level) => (int)(level * (level + 1) / 2) - 1;

    private static (string Spec, uint Cap, float Ratio)[] Lines(BotSpec spec) =>
        spec.SpecLines.Select(line => (line.Spec, line.SpecCap, line.levelRatio)).ToArray();

    [TestCase(eSpecType.AugHealer)]
    public void TheAugHealerTakesTheAugBuild(eSpecType type)
    {
        var spec = new HealerBotSpec(type);
        Assert.That(spec.SpecType, Is.EqualTo(eSpecType.AugHealer));
        Assert.That(Lines(spec), Is.EqualTo(new[] { (Specs.Mending, 33u, 1.0f), (Specs.Augmentation, 42u, 1.0f), (Specs.Pacification, 7u, 0.0f) }));
    }

    [TestCase(eSpecType.MendHealer)]
    [TestCase(eSpecType.None)]
    public void TheMendingHealerTakesTheMendingBuild(eSpecType type)
    {
        var spec = new HealerBotSpec(type);
        Assert.That(spec.SpecType, Is.EqualTo(eSpecType.MendHealer));
        Assert.That(Lines(spec), Is.EqualTo(new[] { (Specs.Mending, 45u, 1.0f), (Specs.Augmentation, 28u, 1.0f), (Specs.Pacification, 10u, 0.0f) }));
    }

    [TestCase(eSpecType.AugHealer)]
    [TestCase(eSpecType.MendHealer)]
    [TestCase(eSpecType.None)]
    public void TheBuildSpendsTheBudgetAllButAFewPoints(eSpecType type)
    {
        int points = new HealerBotSpec(type).SpecLines.Sum(line => Cost(line.SpecCap));
        Assert.That(points, Is.InRange(Budget - 5, Budget));
    }

    [Test]
    public void EveryHealerTakesOneOfTheTwoBuilds()
    {
        Assert.That(BotSpec.GetSpecializationChoices(eCharacterClass.Healer), Is.EqualTo(new[] { eSpecType.AugHealer, eSpecType.MendHealer }));
        var builds = Enumerable.Range(1, 200)
            .Select(id => BotSpec.ChoosePersistentSpecialization(eCharacterClass.Healer, id)).Distinct().ToArray();
        Assert.That(builds, Is.EquivalentTo(new[] { eSpecType.AugHealer, eSpecType.MendHealer }));
    }

    [Test, NonParallelizable]
    public void TheNewHealerBuildsOfARosterAreBalanced()
    {
        BotSpec.ResetHealerBuildBalanceForTests();
        int aug = 0, mend = 0;
        for (int index = 0; index < 70; index++)
        {
            if (BotSpec.TakeNextHealerSpecialization() == eSpecType.AugHealer) aug++;
            else mend++;
        }
        Assert.That(aug, Is.EqualTo(35));
        Assert.That(mend, Is.EqualTo(35));
    }

    [Test, NonParallelizable]
    public void ASavedHealerBuildCountsTowardsTheBalance()
    {
        BotSpec.ResetHealerBuildBalanceForTests();
        for (int index = 0; index < 10; index++) BotSpec.ObserveHealerSpecialization(eSpecType.AugHealer);
        for (int index = 0; index < 5; index++) BotSpec.ObserveHealerSpecialization(eSpecType.MendHealer);
        for (int index = 0; index < 5; index++)
            Assert.That(BotSpec.TakeNextHealerSpecialization(), Is.EqualTo(eSpecType.MendHealer));
        Assert.That(BotSpec.TakeNextHealerSpecialization(), Is.EqualTo(eSpecType.AugHealer), "ten of each: the next starts again");
    }
}
