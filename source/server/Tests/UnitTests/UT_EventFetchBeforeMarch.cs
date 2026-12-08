using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-08: the leader of an event group fetches its comrades waiting at a frontier keep only before the army marches.
    /// </summary>
    [TestFixture]
    public class UT_EventFetchBeforeMarch
    {
        [Test]
        public void AtTheMusterTheArmyHasNotMarched() =>
            Assert.That(AutonomousRvrEventLayer.ArmyHasMarched(false, false), Is.False);

        [Test]
        public void AfterTheMarchOrderNobodyLeavesTheArmy() =>
            Assert.That(AutonomousRvrEventLayer.ArmyHasMarched(true, false), Is.True);

        [Test]
        public void OnceTheBattleBeganNobodyLeavesTheArmy() =>
            Assert.That(AutonomousRvrEventLayer.ArmyHasMarched(false, true), Is.True);

        [Test]
        public void AnUnknownEventCountsAsMarched() =>
            Assert.That(AutonomousRvrEventLayer.ArmyHasMarched("no-such-target"), Is.True);
    }
}
