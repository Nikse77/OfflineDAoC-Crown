using System.Diagnostics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-17: the Spell allocation sampler names the callers of every 50,000th Spell made.</summary>
    [TestFixture]
    public class UT_SpellAllocationSampler
    {
        [Test]
        public void ASiteNamesTheNearestCallersFirst()
        {
            string site = SpellAllocationSampler.Describe(new StackTrace(0, false));
            Assert.That(site, Does.StartWith(nameof(UT_SpellAllocationSampler) + "." + nameof(ASiteNamesTheNearestCallersFirst)));
            Assert.That(site.Split(" < ").Length, Is.LessThanOrEqualTo(SpellAllocationSampler.FramesPerSite));
        }

        [Test]
        public void OneSampleIsTakenEveryFiftyThousandSpells()
        {
            SpellAllocationSampler.TakeReport();
            for (int i = 0; i < SpellAllocationSampler.SampleEvery; i++)
                SpellAllocationSampler.Note();
            string report = SpellAllocationSampler.TakeReport();
            Assert.That(report, Does.Contain("samples=1"));
            Assert.That(report, Does.Contain("made=" + SpellAllocationSampler.SampleEvery));
            Assert.That(SpellAllocationSampler.TakeReport(), Does.StartWith("made=0 samples=0"));
        }
    }
}
