using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-10-30: battleground bots see 4,000 units in a 180 degree arc ahead and 1,200 in the rest of the circle.</summary>
    [TestFixture]
    public class UT_BattlegroundHuntSight
    {
        [TestCase(3900f, 0f, true)]      // straight ahead, far
        [TestCase(3900f, 89f, true)]     // inside the 180 degree arc on the clockwise side
        [TestCase(3900f, 271f, true)]    // inside the 180 degree arc on the other side
        [TestCase(3900f, 90f, false)]    // exactly on the side edge: only the 1,200 side range applies
        [TestCase(3900f, 270f, true)]    // exactly on the other front edge
        [TestCase(3900f, 91f, false)]    // just outside the arc
        [TestCase(3900f, 269f, false)]
        [TestCase(3900f, 180f, false)]   // straight behind, far
        [TestCase(4100f, 0f, false)]     // ahead but beyond 4,000
        [TestCase(790f, 180f, true)]     // behind but close
        [TestCase(790f, 90f, true)]      // beside but close
        [TestCase(810f, 90f, true)]      // beside, inside the 1,200 side range
        [TestCase(810f, 269f, true)]
        [TestCase(810f, 270f, true)]     // the front edge keeps the 4,000 range
        [TestCase(1_190f, 90f, true)]    // beside, just inside 1,200
        [TestCase(1_190f, 180f, true)]   // behind, just inside 1,200
        [TestCase(1_200f, 90f, true)]    // exactly at the side limit
        [TestCase(1_201f, 90f, false)]   // beside, just beyond 1,200
        [TestCase(1_201f, 180f, false)]  // behind, just beyond 1,200
        [TestCase(0f, 180f, true)]
        public void SeesFarAheadAndNearEverywhere(float distance, float angle, bool expected) =>
            Assert.That(AutonomousWorldBotController.BattlegroundSees(distance, angle), Is.EqualTo(expected));

        // Owner 2026-11-20: the frontier and the battlegrounds pick their enemy by the same sight (TryEngageFrontierThreat).
        [TestCase(3900f, 0f, false, true)]
        [TestCase(3900f, 89f, false, true)]
        [TestCase(3900f, 91f, false, false)]
        [TestCase(3900f, 270f, false, true)]
        [TestCase(3900f, 269f, false, false)]
        [TestCase(3900f, 180f, false, false)]   // behind, far: not seen
        [TestCase(3900f, 180f, true, true)]     // behind, far, but firing at a realm-mate: seen
        [TestCase(790f, 180f, false, true)]
        [TestCase(1_190f, 180f, false, true)]
        [TestCase(1_201f, 180f, false, false)]
        [TestCase(4900f, 0f, false, false)]     // ahead, beyond 4,000
        [TestCase(4900f, 0f, true, true)]
        public void TheEngagementSeesWhatTheHuntSeesAndWhoFiresOnTheRealm(float distance, float angle, bool firing, bool expected) =>
            Assert.That(AutonomousWorldBotController.SeesEnemy(distance, angle, firing), Is.EqualTo(expected));

        // Owner 2026-11-28: inside the keep being assaulted the sight is a full circle, so wall and lord-room
        // defenders are not hidden by the field arc.
        [TestCase(3900f, 180f, false, true, true)]
        [TestCase(3900f, 180f, false, false, false)]
        [TestCase(1_201f, 90f, false, true, true)]
        [TestCase(1_201f, 90f, false, false, false)]
        public void InsideTheAssaultedKeepTheSightIsFullCircle(float distance, float angle, bool firing, bool inside, bool expected) =>
            Assert.That(AutonomousWorldBotController.SeesEnemy(distance, angle, firing, inside), Is.EqualTo(expected));

        // Owner 2026-11-28: the 700-unit assault focus stays outside the keep; inside, defenders are eligible even
        // beyond it, so the party does not ignore the lord room and the walls.
        [TestCase(true, false, false, 1000f, false)]
        [TestCase(true, true, false, 5000f, true)]
        [TestCase(true, false, true, 5000f, true)]
        [TestCase(true, false, false, 700f, true)]
        [TestCase(false, false, false, 5000f, true)]
        public void AssaultFocusKeepsTheFieldLimitButAllowsTheKeepInterior(
            bool assaultFocus, bool insideAssaultKeep, bool firing, float distance, bool expected) =>
            Assert.That(AutonomousWorldBotController.AssaultTargetEligible(
                assaultFocus, insideAssaultKeep, firing, distance), Is.EqualTo(expected));
    }
}
