using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-11-08: a bot near its merchant that has not come closer for 10 seconds is put beside it.</summary>
[TestFixture]
public class UT_SupplyMerchantSnap
{
    [Test]
    public void ABotStalledNearTheMerchantIsPlacedBesideIt()
    {
        Assert.That(AutonomousSupplyMerchantSpace.ShouldSnap(700, AutonomousSupplyMerchantSpace.SnapAfterStalledMs, false), Is.True);
        Assert.That(AutonomousSupplyMerchantSpace.ShouldSnap(700, AutonomousSupplyMerchantSpace.SnapAfterStalledMs - 1, false), Is.False);
    }

    [Test]
    public void AFarBotOrOneInCombatIsNotPlaced()
    {
        Assert.That(AutonomousSupplyMerchantSpace.ShouldSnap(AutonomousSupplyMerchantSpace.SpotSearchRange + 1, 60_000, false), Is.False);
        Assert.That(AutonomousSupplyMerchantSpace.ShouldSnap(700, 60_000, true), Is.False);
    }
}
