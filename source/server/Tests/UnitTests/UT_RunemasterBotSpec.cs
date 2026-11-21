using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-11-21: the Runemaster has two builds, Runecarving 47 or Darkness 50, and everything else in Suppression, and a third line with a small cap that takes the points the others cannot spend.</summary>
[TestFixture]
public class UT_RunemasterBotSpec
{
    private static (string Spec, uint Cap, float Ratio)[] Lines(RunemasterBotSpec spec) =>
        spec.SpecLines.Select(line => (line.Spec, line.SpecCap, line.levelRatio)).ToArray();

    [Test]
    public void TheRunecarvingBuildIs47RunecarvingTheRestSuppressionAndAFewPointsInDarkness()
    {
        var spec = new RunemasterBotSpec(eSpecType.RuneRune);
        Assert.That(spec.SpecType, Is.EqualTo(eSpecType.RuneRune));
        Assert.That(Lines(spec), Is.EqualTo(new[] { (Specs.Runecarving, 47u, 1.0f), (Specs.Suppression, 50u, 0.0f), (Specs.Darkness, 5u, 0.0f) }));
    }

    [Test]
    public void TheDarknessBuildIs50DarknessTheRestSuppressionAndAFewPointsInRunecarving()
    {
        var spec = new RunemasterBotSpec(eSpecType.DarkRune);
        Assert.That(spec.SpecType, Is.EqualTo(eSpecType.DarkRune));
        Assert.That(Lines(spec), Is.EqualTo(new[] { (Specs.Darkness, 50u, 1.0f), (Specs.Suppression, 50u, 0.0f), (Specs.Runecarving, 4u, 0.0f) }));
    }

    [Test]
    public void WithNoBuildAskedOneOfTheTwoIsChosen()
    {
        for (int i = 0; i < 20; i++)
            Assert.That(new RunemasterBotSpec(eSpecType.None).SpecType, Is.AnyOf(eSpecType.DarkRune, eSpecType.RuneRune));
    }
}
