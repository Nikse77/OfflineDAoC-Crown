using DOL.GS;
using DOL.GS.Keeps;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-07 (relic raid plan): relic keep door 2 is always open; relic keep doors use a 96 navmesh box.</summary>
    [TestFixture]
    public class UT_RelicKeepDoors
    {
        [TestCase(true, 11181102, true)]    // Castle Excalibur door 2
        [TestCase(true, 210999902, true)]   // Dun Dagda door 2
        [TestCase(true, 11181101, false)]   // the gate stays a gate
        [TestCase(true, 210999910, false)]  // inner door 10
        [TestCase(true, 210999911, false)]  // inner door 11
        [TestCase(false, 1050102, false)]   // door 2 of an ordinary keep is untouched
        public void OnlyRelicDoorTwoIsAlwaysOpen(bool relicKeep, int doorId, bool expected) =>
            Assert.That(GameKeepDoor.IsAlwaysOpenRelicDoorFor(relicKeep, doorId), Is.EqualTo(expected));

        [Test]
        public void ADoorWithoutKeepIsNotForcedOpen() =>
            Assert.That(new GameKeepDoor { DoorId = 11181102 }.IsAlwaysOpenRelicDoor, Is.False);

        [TestCase(true, 96f)]
        [TestCase(false, 64f)]
        public void RelicKeepDoorsSearchAWiderBox(bool relicKeepDoor, float expected) =>
            Assert.That(LocalPathfindingMgr.DoorPolyHalfExtent(relicKeepDoor), Is.EqualTo(expected));
    }
}
