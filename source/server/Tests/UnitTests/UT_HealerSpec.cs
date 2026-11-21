using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Owner 2026-11-21: the Healer has one build, Mending 45, Augmentation 28 and Pacification 10. A line at level n costs n (n + 1) / 2 - 1 of the
/// 1,494 points of a Healer.
/// </summary>
[TestFixture]
public class UT_HealerSpec
{
    private const int Budget = 1_494;

    private static int Cost(uint level) => (int)(level * (level + 1) / 2) - 1;

    private static (string Spec, uint Cap, float Ratio)[] Lines(BotSpec spec) =>
        spec.SpecLines.Select(line => (line.Spec, line.SpecCap, line.levelRatio)).ToArray();

    [TestCase(eSpecType.AugHealer)]
    [TestCase(eSpecType.None)]
    public void TheHealerHasOneBuild(eSpecType type)
    {
        var spec = new HealerBotSpec(type);
        Assert.That(spec.SpecType, Is.EqualTo(eSpecType.AugHealer));
        Assert.That(Lines(spec), Is.EqualTo(new[] { (Specs.Mending, 45u, 1.0f), (Specs.Augmentation, 28u, 1.0f), (Specs.Pacification, 10u, 0.0f) }));
        Assert.That(HealerBotSpec.MinimumMending, Is.EqualTo(45u));
    }

    [Test]
    public void TheBuildSpendsTheBudgetAllButAPoint()
    {
        int points = new HealerBotSpec(eSpecType.None).SpecLines.Sum(line => Cost(line.SpecCap));
        Assert.That(points, Is.InRange(Budget - 5, Budget));
    }

    [Test]
    public void EveryHealerTakesTheOnlyBuild()
    {
        Assert.That(BotSpec.GetSpecializationChoices(eCharacterClass.Healer), Is.EqualTo(new[] { eSpecType.AugHealer }));
        Assert.That(Enumerable.Range(1, 200).All(id => BotSpec.ChoosePersistentSpecialization(eCharacterClass.Healer, id) == eSpecType.AugHealer));
    }
}
