using System.Numerics;
using DOL.Database;
using DOL.GS;
using DOL.GS.Styles;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-15: autonomous stealth bots opening from stealth. A hidden assassin tries Perforate Artery in the target's
    /// front half and Backstab II/I in its rear half; a short positioning attempt is allowed before the anytime backup. Hidden
    /// archers open with Critical Shot under the native target conditions and nocking stealth chance.
    /// </summary>
    [TestFixture]
    public class UT_StealthOpeners
    {
        [TestCase(true, true, false, false, 343)]    // front half: Perforate Artery
        [TestCase(true, false, true, true, 0)]       // front half without Perforate: no opener, anytime backup
        [TestCase(false, false, true, true, 339)]    // rear half: Backstab II first
        [TestCase(false, false, false, true, 335)]   // rear half without Backstab II: Backstab I
        [TestCase(false, false, false, false, 0)]    // no opener learned
        public void TheOpenerFollowsTheHalfAndTheBestStyle(bool front, bool perforate, bool backstabTwo, bool backstab, int expected) =>
            Assert.That(BotStealthOpeners.PreferredStyleId(front, perforate, backstabTwo, backstab), Is.EqualTo(expected));

        [Test]
        public void TheFrontHalfIsTheHalfPlaneInFrontOfTheTarget()
        {
            Vector2 target = new(0, 0);
            Vector2 forward = new(1, 0);
            Assert.That(BotStealthOpeners.InFrontHalf(target, forward, new Vector2(100, 0)), Is.True);
            Assert.That(BotStealthOpeners.InFrontHalf(target, forward, new Vector2(100, 100)), Is.True);
            Assert.That(BotStealthOpeners.InFrontHalf(target, forward, new Vector2(-100, 0)), Is.False);
            Assert.That(BotStealthOpeners.InFrontHalf(target, forward, new Vector2(-100, 100)), Is.False);
        }

        [Test]
        public void TheOpenerPointIsInFrontOrBehindAtTheGivenDistance()
        {
            Vector2 target = new(100, 100);
            Vector2 forward = new(1, 0);
            Assert.That(BotStealthOpeners.OpenerPoint(target, forward, 100, front: true), Is.EqualTo(new Vector2(200, 100)));
            Assert.That(BotStealthOpeners.OpenerPoint(target, forward, 100, front: false), Is.EqualTo(new Vector2(0, 100)));
            Assert.That(BotStealthOpeners.OpenerPoint(target, Vector2.Zero, 50, front: true), Is.EqualTo(new Vector2(150, 100)));
            Assert.That(BotStealthOpeners.OpenerPoint(target, forward, -10, front: true), Is.EqualTo(target));
        }

        [TestCase(false, false, false, true)]
        [TestCase(true, false, false, false)]
        [TestCase(false, true, false, false)]
        [TestCase(false, false, true, false)]
        public void CriticalShotRequiresAStillTarget(bool runningFast, bool swingingInCombat, bool mezzed, bool allowed) =>
            Assert.That(BotStealthOpeners.CriticalShotTargetAllowed(runningFast, swingingInCombat, mezzed), Is.EqualTo(allowed));

        [TestCase(eRangedAttackType.Normal, eRangedAttackState.None, true)]
        [TestCase(eRangedAttackType.Normal, eRangedAttackState.Aim, false)]
        [TestCase(eRangedAttackType.Normal, eRangedAttackState.ReadyToFire, false)]
        [TestCase(eRangedAttackType.Normal, eRangedAttackState.Fire, false)]
        [TestCase(eRangedAttackType.Critical, eRangedAttackState.None, false)]
        [TestCase(eRangedAttackType.RapidFire, eRangedAttackState.None, false)]
        public void ACriticalShotOnlyStartsANewShot(eRangedAttackType type, eRangedAttackState state, bool allowed) =>
            Assert.That(BotStealthOpeners.CriticalShotWindow(type, state), Is.EqualTo(allowed));

        [TestCase(eRangedAttackType.Critical, eRangedAttackState.Aim, true)]
        [TestCase(eRangedAttackType.Critical, eRangedAttackState.ReadyToFire, true)]
        [TestCase(eRangedAttackType.Critical, eRangedAttackState.Fire, true)]
        [TestCase(eRangedAttackType.Critical, eRangedAttackState.None, false)]
        [TestCase(eRangedAttackType.Normal, eRangedAttackState.Aim, false)]
        public void AStartedCriticalShotStaysInProgress(eRangedAttackType type, eRangedAttackState state, bool expected) =>
            Assert.That(BotStealthOpeners.CriticalShotInProgress(type, state), Is.EqualTo(expected));

        [TestCase(40, 50, false, 80)]
        [TestCase(40, 50, true, 60)]
        [TestCase(35, 50, true, 50)]
        [TestCase(0, 50, true, -20)]
        public void TheNockingStealthChanceIsTheNativeOne(int stealthSpec, int level, bool criticalShot, int expected) =>
            Assert.That(BotStealthOpeners.StealthStayChance(stealthSpec, level, criticalShot), Is.EqualTo(expected));

        private static Style OpenerStyle(int id, bool stealth = true, bool positional = true) =>
            new(new DbStyle
            {
                Name = "test",
                ID = id,
                SpecKeyName = Specs.Critical_Strike,
                SpecLevelRequirement = 2,
                StealthRequirement = stealth,
                OpeningRequirementType = positional ? (int)Style.eOpening.Positional : (int)Style.eOpening.Offensive,
            }, null);

        [Test]
        public void OnlyTheThreeAssassinOpenersAreStealthOpeners()
        {
            Assert.That(BotStealthOpeners.IsAssassinOpenerStyle(OpenerStyle(335)), Is.True);
            Assert.That(BotStealthOpeners.IsAssassinOpenerStyle(OpenerStyle(339)), Is.True);
            Assert.That(BotStealthOpeners.IsAssassinOpenerStyle(OpenerStyle(343)), Is.True);
            Assert.That(BotStealthOpeners.IsAssassinOpenerStyle(OpenerStyle(343, stealth: false)), Is.False);
            Assert.That(BotStealthOpeners.IsAssassinOpenerStyle(OpenerStyle(343, positional: false)), Is.False);
            Assert.That(BotStealthOpeners.IsAssassinOpenerStyle(OpenerStyle(1)), Is.False);
            Assert.That(BotStealthOpeners.IsAssassinOpenerStyle(null), Is.False);
        }
    }
}
