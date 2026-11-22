using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Owner 2026-11-22: the Spiritmaster has one RvR build, Darkness 40 / Suppression 26 / Summoning 25. A line at level n costs
/// n (n + 1) / 2 - 1 of the 1,494 points of a Spiritmaster.
/// </summary>
[TestFixture]
public class UT_SpiritmasterSpec
{
    private const int Budget = 1_494;

    private static int Cost(uint level) => (int)(level * (level + 1) / 2) - 1;

    [Test]
    public void TheHybridSpiritmasterHasOneBuild()
    {
        var spec = new SpiritmasterBotSpec(eSpecType.HybridSpirit);
        Assert.That(spec.SpecType, Is.EqualTo(eSpecType.HybridSpirit));
        Assert.That(spec.SpecLines.Select(line => (line.Spec, line.SpecCap)),
            Is.EqualTo(new[] { (Specs.Darkness, 40u), (Specs.Suppression, 26u), (Specs.Summoning, 25u) }));
        Assert.That(spec.SpecLines.Sum(line => Cost(line.SpecCap)), Is.InRange(Budget - 1, Budget));
    }

    [Test]
    public void EverySpiritmasterTakesTheHybridBuild()
    {
        Assert.That(BotSpec.GetSpecializationChoices(eCharacterClass.Spiritmaster), Is.EqualTo(new[] { eSpecType.HybridSpirit }));
        Assert.That(Enumerable.Range(1, 200).All(id =>
            BotSpec.ChoosePersistentSpecialization(eCharacterClass.Spiritmaster, id) == eSpecType.HybridSpirit), Is.True);
    }
}
