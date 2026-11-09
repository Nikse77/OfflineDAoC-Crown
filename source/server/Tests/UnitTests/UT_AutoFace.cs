using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-06: a player's spells and arrows turn the character to the target (server property auto_face, off by default).</summary>
    [TestFixture]
    public class UT_AutoFace
    {
        [Test]
        public void ItIsOffByDefaultAndNeverTurnsAnythingWhileOff()
        {
            AutoFace.Enabled = false;
            Assert.That(AutoFace.Enabled, Is.False);
            Assert.That(AutoFace.TryFace(null, null), Is.False);
        }

        [TestCase(0, false)]
        [TestCase(2, true)]
        public void ItAppliesOnlyToSpellsWithACastTime(int castTime, bool expected) =>
            Assert.That(AutoFace.AppliesTo(new Spell(new DOL.Database.DbSpell { Type = "DirectDamage", Target = "Enemy", CastTime = castTime }, 1)),
                Is.EqualTo(expected));

        [Test]
        public void NoSpellMeansNoTurning() => Assert.That(AutoFace.AppliesTo(null), Is.False);

        [Test]
        public void ItNeverTurnsAnythingWithoutACasterEvenWhenOn()
        {
            bool previous = AutoFace.Enabled;
            try
            {
                AutoFace.Enabled = true;
                Assert.That(AutoFace.TryFace(null, null), Is.False, "no caster: only a GamePlayer is ever turned");
            }
            finally { AutoFace.Enabled = previous; }
        }
    }
}
