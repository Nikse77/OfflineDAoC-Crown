using DOL.AI.Brain;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_PartyBuffHold
{
    // heldMilliseconds, anyoneFighting, membersStillBuffing
    [TestCase(0L, false, 3, false, TestName = "a party that has just reached its muster waits for its casters")]
    [TestCase(30_000L, false, 2, false, TestName = "still buffing after half a minute: it keeps waiting")]
    [TestCase(180_000L, false, 1, false, TestName = "the old cap of three minutes no longer ends the wait")]
    [TestCase(299_999L, false, 1, false, TestName = "one millisecond before the cap")]
    [TestCase(300_000L, false, 1, true, TestName = "the cap: it goes anyway")]
    [TestCase(10_000L, false, 0, true, TestName = "nobody has a buff left: it goes at once")]
    [TestCase(0L, false, 0, true, TestName = "a party with no buffer does not wait at all")]
    [TestCase(5_000L, true, 3, true, TestName = "a fight ends the wait: the party reacts as it always did")]
    public void ThePartyWaitsOnlyWhileSomeoneStillBuffs(long held, bool fighting, int buffing, bool expected) =>
        Assert.That(AutonomousBotGroupCoordinator.BuffHoldDone(held, fighting, buffing), Is.EqualTo(expected));

    // inCombat, movingBardCompanion
    [TestCase(false, false, true, TestName = "a stationary song class out of combat keeps only its speed song")]
    [TestCase(true, false, false, TestName = "in a fight it twists as before")]
    [TestCase(false, true, false, TestName = "a moving Bard companion also twists its endurance song")]
    public void SpeedIsTheOnlySongOutOfCombatExceptForAMovingBardCompanion(bool inCombat, bool movingBardCompanion, bool expected) =>
        Assert.That(BotBrain.OnlySpeedSongOutOfCombat(inCombat, movingBardCompanion), Is.EqualTo(expected));

    [Test]
    public void TheCapIsFiveMinutes() =>
        Assert.That(AutonomousBotGroupCoordinator.BuffHoldCapMilliseconds, Is.EqualTo(300_000));

    // idleTick, lastCastTick, now
    [TestCase(0L, 0L, 5_000L, false, TestName = "a caster that has not finished a scan is not settled")]
    [TestCase(1_000L, 0L, 5_000L, true, TestName = "a scan that found nothing, no cast since: settled")]
    [TestCase(1_000L, 1_000L, 5_000L, false, TestName = "a cast at the same moment is not settled")]
    [TestCase(1_000L, 3_000L, 5_000L, false, TestName = "a cast after the last empty scan: more may follow")]
    [TestCase(1_000L, 500L, 61_000L, true, TestName = "an empty scan still counts for a minute")]
    [TestCase(1_000L, 500L, 61_001L, false, TestName = "an old empty scan no longer counts")]
    public void ACasterIsSettledAfterAnEmptyScanAndNoCastSince(long idle, long cast, long now, bool expected) =>
        Assert.That(BotBrain.BuffsSettled(idle, cast, now), Is.EqualTo(expected));

    /// <summary>Owner 2026-12-08: no buffs between departure and arrival on an army's march, the speed spell excepted.</summary>
    [TestCase(true, true, true, TestName = "on the march the speed spell is kept up")]
    [TestCase(true, false, false, TestName = "on the march no other buff is cast")]
    [TestCase(false, false, true, TestName = "off the march every buff as before")]
    public void AnArmyMarchKeepsOnlyTheSpeedSpell(bool armyMarching, bool speedSpell, bool expected) =>
        Assert.That(AutonomousGroupMarchRoster.ArmyMarchAllowsBuff(armyMarching, speedSpell), Is.EqualTo(expected));

    [TestCase(true, false, true, false, false, TestName = "on the march an enemy only in the aggro list keeps the speed")]
    [TestCase(true, true, false, false, true, TestName = "on the march the combat flag stops the speed")]
    [TestCase(true, false, false, true, true, TestName = "on the march attacking stops the speed")]
    [TestCase(false, false, true, false, true, TestName = "off the march the aggro list stops it as before")]
    [TestCase(true, false, false, false, false, TestName = "on the march with no fight the speed is kept")]
    public void SpeedIsKeptOnAnArmyMarch(bool armyMarching, bool inCombat, bool hasAggro, bool attacking, bool stops) =>
        Assert.That(AutonomousGroupMarchRoster.FightStopsSpeed(armyMarching, inCombat, hasAggro, attacking), Is.EqualTo(stops));

    [TestCase(123_531f, 4_500, true, TestName = "far from the keep the army is marching")]
    [TestCase(4_501f, 4_500, true, TestName = "just outside the camp radius")]
    [TestCase(4_500f, 4_500, false, TestName = "inside the camp radius the buffs come back")]
    public void TheMarchEndsAtTheCampRadius(float toTarget, int arrivalRadius, bool expected) =>
        Assert.That(AutonomousGroupMarchRoster.OnArmyMarch(toTarget, arrivalRadius), Is.EqualTo(expected));

    [Test]
    public void NoBotIsNotOnAnArmyMarch()
    {
        Assert.That(AutonomousGroupMarchRoster.IsArmyMarching(null, 1_000), Is.False);
    }

    // Owner 2026-12-09: the army march mark no longer lapses after a pause; it stands while the bot is in the column.
    [TestCase(true, false, true, TestName = "a mark checked recently stands")]
    [TestCase(false, true, true, TestName = "an older mark stands while the bot is in the column")]
    [TestCase(false, false, false, TestName = "out of the column the mark ends")]
    public void TheArmyMarchMarkStandsForTheWholeMarch(bool recent, bool inColumn, bool stands) =>
        Assert.That(AutonomousGroupMarchRoster.ArmyMarkStands(recent, () => inColumn), Is.EqualTo(stands));
}
