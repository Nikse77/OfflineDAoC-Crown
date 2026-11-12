using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_FriarSpec
{
    [TestCase(eSpecType.StaffFriar)]
    [TestCase(eSpecType.RejuvFriar)]
    [TestCase(eSpecType.EnhanceFriar)]
    [TestCase(eSpecType.None)]
    public void EveryFriarBuildTrainsRejuvenationToAtLeastTwentyFive(eSpecType type)
    {
        // The build is rolled at random inside each type: look at a few hundred of them.
        for (int roll = 0; roll < 400; roll++)
        {
            var spec = new FriarBotSpec(type);
            BotSpecLine rejuvenation = spec.SpecLines.Single(line => line.Spec == Specs.Rejuvenation);
            Assert.That(rejuvenation.SpecCap, Is.GreaterThanOrEqualTo(25u), $"{spec.SpecType}: the cap");
            Assert.That(rejuvenation.levelRatio, Is.GreaterThanOrEqualTo(0.5f), $"{spec.SpecType}: funded for half the level");
        }
    }

    [Test]
    public void TheMinimumIsTheOneTheOwnerAskedFor()
    {
        Assert.That(FriarBotSpec.MinimumRejuvenation, Is.EqualTo(25u));
        Assert.That(FriarBotSpec.MinimumRejuvenationRatio * 50, Is.GreaterThanOrEqualTo(25f), "by level 50 the share asks for 25");
    }

    [Test]
    public void NoFriarBuildLeavesTheStaffUntrained()
    {
        // Owner 2026-11-12: "staff 0 non va bene, almeno qualche punto".
        foreach (eSpecType type in new[] { eSpecType.StaffFriar, eSpecType.RejuvFriar, eSpecType.EnhanceFriar, eSpecType.None })
            for (int roll = 0; roll < 400; roll++)
            {
                var spec = new FriarBotSpec(type);
                Assert.That(spec.SpecLines.Any(line => line.Spec == Specs.Staff && line.SpecCap >= 10u), Is.True,
                    $"{spec.SpecType}: a staff line with some points");
            }
    }

    [Test]
    public void ABuildStillHasItsStaffAndEnhancement()
    {
        for (int roll = 0; roll < 200; roll++)
        {
            var spec = new FriarBotSpec(eSpecType.StaffFriar);
            Assert.That(spec.SpecLines.Single(line => line.Spec == Specs.Staff).SpecCap, Is.GreaterThanOrEqualTo(36u));
            Assert.That(spec.SpecLines.Single(line => line.Spec == Specs.Enhancement).SpecCap, Is.GreaterThanOrEqualTo(35u));
        }
    }
}
