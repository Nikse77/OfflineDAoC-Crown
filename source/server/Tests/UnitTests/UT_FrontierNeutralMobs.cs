using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-14: the monsters of the frontier zones never attack first.</summary>
    [TestFixture]
    public class UT_FrontierNeutralMobs
    {
        [Test]
        public void AMonsterInAFrontierZoneIsNeutral()
        {
            Assert.Multiple(() =>
            {
                Assert.That(FrontierNeutralMobs.IsNeutral(eRealm.None, 1, 11), Is.True, "Forest Sauvage");
                Assert.That(FrontierNeutralMobs.IsNeutral(eRealm.None, 100, 115), Is.True, "Odin's Gate");
                Assert.That(FrontierNeutralMobs.IsNeutral(eRealm.None, 200, 214), Is.True, "Emain Macha");
            });
        }

        [Test]
        public void RealmNpcsAndMonstersElsewhereAreNotTouched()
        {
            Assert.Multiple(() =>
            {
                Assert.That(FrontierNeutralMobs.IsNeutral(eRealm.Albion, 1, 11), Is.False, "a realm guard in the frontier");
                Assert.That(FrontierNeutralMobs.IsNeutral(eRealm.None, 1, 0), Is.False, "Camelot Hills is not frontier");
                Assert.That(FrontierNeutralMobs.IsNeutral(eRealm.None, 249, 249), Is.False, "Darkness Falls");
                Assert.That(FrontierNeutralMobs.IsNeutral(eRealm.None, 1, null), Is.False, "no zone");
            });
        }
    }
}
