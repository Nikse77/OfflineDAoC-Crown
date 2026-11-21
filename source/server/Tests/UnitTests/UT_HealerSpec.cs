using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Owner 2026-11-20: the Healer's Mending is at least 41 in both builds; two thirds of the Healers take Augmentation 35 (the
/// Augmentation family) and a third Pacification 35. Both spend the whole 1,494 points (a line at level n costs n (n + 1) / 2 - 1).
/// </summary>
[TestFixture]
public class UT_HealerSpec
{
    private const int Budget = 1_494;

    private static int Cost(uint level) => (int)(level * (level + 1) / 2) - 1;

    private static int Points(BotSpec spec) => spec.SpecLines.Sum(line => Cost(line.SpecCap));

    private static uint Cap(BotSpec spec, string line) => spec.SpecLines.Single(l => l.Spec == line).SpecCap;

    [TestCase(eSpecType.AugHealer)]
    [TestCase(eSpecType.PacHealer)]
    [TestCase(eSpecType.None)]
    public void EveryHealerBuildHasMendingAtLeast41AndSpendsTheBudgetAtMost(eSpecType type)
    {
        for (int roll = 0; roll < 400; roll++)
        {
            var spec = new HealerBotSpec(type);
            Assert.That(Cap(spec, Specs.Mending), Is.GreaterThanOrEqualTo(41u), $"{spec.SpecType}: Mending");
            Assert.That(Cap(spec, Specs.Mending), Is.GreaterThanOrEqualTo(HealerBotSpec.MinimumMending));
            Assert.That(Points(spec), Is.LessThanOrEqualTo(Budget), $"{spec.SpecType}: the points spent");
            Assert.That(Points(spec), Is.GreaterThanOrEqualTo(Budget - 5), $"{spec.SpecType}: the budget is used");
        }
    }

    [Test]
    public void TheAugmentationFamilyHasAugmentation35AndThePacificationFamilyPacification35()
    {
        var aug = new HealerBotSpec(eSpecType.AugHealer);
        Assert.That(aug.SpecType, Is.EqualTo(eSpecType.AugHealer));
        Assert.That(Cap(aug, Specs.Augmentation), Is.EqualTo(35u));
        Assert.That(Cap(aug, Specs.Pacification), Is.EqualTo(3u));

        var pac = new HealerBotSpec(eSpecType.PacHealer);
        Assert.That(pac.SpecType, Is.EqualTo(eSpecType.PacHealer));
        Assert.That(Cap(pac, Specs.Pacification), Is.EqualTo(35u));
        Assert.That(Cap(pac, Specs.Augmentation), Is.EqualTo(3u));
    }

    [Test]
    public void MendingGetsTheFirstPointsAndTheThirdLineTheLast()
    {
        foreach (eSpecType type in new[] { eSpecType.AugHealer, eSpecType.PacHealer })
        {
            var spec = new HealerBotSpec(type);
            float mending = spec.SpecLines.Single(line => line.Spec == Specs.Mending).levelRatio;
            Assert.That(spec.SpecLines.Where(line => line.Spec != Specs.Mending).Max(line => line.levelRatio), Is.LessThan(mending));
            Assert.That(spec.SpecLines.Min(line => line.levelRatio), Is.GreaterThan(0f), "the third line is trained below level 50 too");
        }
    }

    [Test]
    public void WithNoFamilyAboutTwoThirdsOfTheHealersAreTheAugmentationBuild()
    {
        int augmentation = Enumerable.Range(0, 3_000).Count(_ => new HealerBotSpec(eSpecType.None).SpecType == eSpecType.AugHealer);
        Assert.That(augmentation, Is.InRange(1_850, 2_150), "2/3 of 3,000 is 2,000");
    }

    // Owner 2026-11-21: the gamebots take their family by bot id (ChoosePersistentSpecialization), so the two thirds must hold there too.
    [Test]
    public void TwoThirdsOfThePersistentHealersTakeTheAugmentationFamily()
    {
        var families = Enumerable.Range(1, 3_000).Select(id => BotSpec.ChoosePersistentSpecialization(eCharacterClass.Healer, id)).ToList();
        int augmentation = families.Count(f => f == eSpecType.AugHealer);
        Assert.That(families.All(f => f is eSpecType.AugHealer or eSpecType.PacHealer));
        Assert.That(augmentation, Is.InRange(1_900, 2_100), "about 2,000 of 3,000");
        Assert.That(BotSpec.ChoosePersistentSpecialization(eCharacterClass.Healer, 77), Is.EqualTo(BotSpec.ChoosePersistentSpecialization(eCharacterClass.Healer, 77)));
    }
}
