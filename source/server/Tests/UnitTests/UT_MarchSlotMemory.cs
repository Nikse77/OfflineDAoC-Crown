using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-11-08: a column slot that one member could not reach is not given to the rest of the army for a while.</summary>
[TestFixture]
public class UT_MarchSlotMemory
{
    [SetUp] public void Clear() => AutonomousMarchSlotMemory.ClearForTests();

    [Test]
    public void AMarkedSlotIsUnreachableForTheNextThreeMinutesOnly()
    {
        AutonomousMarchSlotMemory.MarkUnreachable(100, 652852, 609798, 1_000);

        Assert.That(AutonomousMarchSlotMemory.IsUnreachable(100, 652852, 609798, 100_000), Is.True);
        Assert.That(AutonomousMarchSlotMemory.IsUnreachable(100, 652852, 609798, 1_000 + AutonomousMarchSlotMemory.RememberMilliseconds), Is.False);
    }

    [Test]
    public void ANeighbouringSlotOfTheSameColumnIsCoveredButAFarOneIsNot()
    {
        AutonomousMarchSlotMemory.MarkUnreachable(100, 652852, 609798, 0);

        Assert.That(AutonomousMarchSlotMemory.IsUnreachable(100, 652852 + 700, 609798 - 600, 10), Is.True);
        Assert.That(AutonomousMarchSlotMemory.IsUnreachable(100, 652852 + 5_000, 609798, 10), Is.False);
    }

    [Test]
    public void ASlotOfAnotherRegionIsNotAffected()
    {
        AutonomousMarchSlotMemory.MarkUnreachable(100, 652852, 609798, 0);

        Assert.That(AutonomousMarchSlotMemory.IsUnreachable(200, 652852, 609798, 10), Is.False);
    }
}
