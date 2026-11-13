using DOL.GS.Keeps;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_WarmapSlots
    {
        [TestCase(50, 0, 0)]
        [TestCase(56, 0, 6)]
        [TestCase(75, 1, 0)]
        [TestCase(81, 1, 6)]
        [TestCase(100, 2, 0)]
        [TestCase(106, 2, 6)]
        public void AKeepOfTheOldFrontiersKeepsItsSlot(int keepId, int page, int slot)
        {
            Assert.That(WarmapSlots.TryGetSlot(keepId, out int gotPage, out int gotSlot, out int tower), Is.True);
            Assert.That((gotPage, gotSlot, tower), Is.EqualTo((page, slot, 0)));
        }

        [TestCase(57)]   // Castle Excalibur
        [TestCase(58)]   // Castle Myrddin: slot 8 would read as Midgard slot 0 (Bledmeer)
        [TestCase(82)]   // Grallarhorn Faste
        [TestCase(110)]  // Dun Dagda: would land on the Agramon page
        [TestCase(111)]  // Dun Lamfhota
        [TestCase(198)]  // Mjollner Faste
        [TestCase(20)]   // portal keeps
        [TestCase(25)]
        [TestCase(125)]
        public void AKeepWithoutAValidSlotIsNotSent(int keepId) =>
            Assert.That(WarmapSlots.TryGetSlot(keepId, out _, out _, out _), Is.False);

        [Test]
        public void EverySlotByteStaysOnItsOwnPageAndSlot()
        {
            for (int keepId = 0; keepId < 256; keepId++)
            {
                if (!WarmapSlots.TryGetSlot(keepId, out int page, out int slot, out int tower)) continue;
                byte b = WarmapSlots.SlotByte(page, slot, tower);
                Assert.That(((b >> 6) & 3, (b >> 3) & 7, b & 7), Is.EqualTo((page, slot, tower)), $"keep {keepId}");
            }
        }

        [Test]
        public void TheSlotMatchesTheByteTheClientAlreadyGotForTheKeepsThatKeepThem()
        {
            // Caer Hurbury (55): page 0, slot 5 -> 0x28; Dun Crauchon (100): page 2, slot 0 -> 0x80
            WarmapSlots.TryGetSlot(55, out int p1, out int s1, out int t1);
            WarmapSlots.TryGetSlot(100, out int p2, out int s2, out int t2);
            Assert.That(WarmapSlots.SlotByte(p1, s1, t1), Is.EqualTo(0x28));
            Assert.That(WarmapSlots.SlotByte(p2, s2, t2), Is.EqualTo(0x80));
        }
    }
}
