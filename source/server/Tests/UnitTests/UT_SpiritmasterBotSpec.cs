using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-11-21: the Spiritmaster has two builds, Darkness 46 with Suppression 26 or Suppression 41 with Darkness 35, the rest in Summoning.</summary>
[TestFixture]
public class UT_SpiritmasterBotSpec
{
    private static (string Spec, uint Cap, float Ratio)[] Lines(SpiritmasterBotSpec spec) =>
        spec.SpecLines.Select(line => (line.Spec, line.SpecCap, line.levelRatio)).ToArray();

    [Test]
    public void TheDarknessBuildIs46Darkness26SuppressionAndTheRestSummoning()
    {
        var spec = new SpiritmasterBotSpec(eSpecType.DarkSpirit);
        Assert.That(spec.SpecType, Is.EqualTo(eSpecType.DarkSpirit));
        Assert.That(Lines(spec), Is.EqualTo(new[] { (Specs.Darkness, 46u, 1.0f), (Specs.Suppression, 26u, 1.0f), (Specs.Summoning, 10u, 0.0f) }));
    }

    [Test]
    public void TheSuppressionBuildIs41Suppression35DarknessAndTheRestSummoning()
    {
        var spec = new SpiritmasterBotSpec(eSpecType.SuppSpirit);
        Assert.That(spec.SpecType, Is.EqualTo(eSpecType.SuppSpirit));
        Assert.That(Lines(spec), Is.EqualTo(new[] { (Specs.Suppression, 41u, 1.0f), (Specs.Darkness, 35u, 1.0f), (Specs.Summoning, 3u, 0.0f) }));
    }

    [Test]
    public void WithNoBuildAskedOneOfTheTwoIsChosen()
    {
        for (int i = 0; i < 20; i++)
            Assert.That(new SpiritmasterBotSpec(eSpecType.None).SpecType, Is.AnyOf(eSpecType.DarkSpirit, eSpecType.SuppSpirit));
    }
}
