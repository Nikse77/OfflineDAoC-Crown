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
    [TestCase(119_999L, false, 1, false, TestName = "one millisecond before the cap")]
    [TestCase(120_000L, false, 1, true, TestName = "the cap: it goes anyway")]
    [TestCase(10_000L, false, 0, true, TestName = "nobody has a buff left: it goes at once")]
    [TestCase(0L, false, 0, true, TestName = "a party with no buffer does not wait at all")]
    [TestCase(5_000L, true, 3, true, TestName = "a fight ends the wait: the party reacts as it always did")]
    public void ThePartyWaitsOnlyWhileSomeoneStillBuffs(long held, bool fighting, int buffing, bool expected) =>
        Assert.That(AutonomousBotGroupCoordinator.BuffHoldDone(held, fighting, buffing), Is.EqualTo(expected));

    // autonomousGamebot, inCombat
    [TestCase(true, false, true, TestName = "a gamebot out of combat keeps only its speed song, standing or walking")]
    [TestCase(true, true, false, TestName = "in a fight it twists as before")]
    [TestCase(false, false, false, TestName = "a companion or player-led bot keeps twisting")]
    [TestCase(false, true, false, TestName = "and in a fight")]
    public void ASongClassOutOfCombatKeepsOnlyTheSpeedSong(bool gamebot, bool inCombat, bool expected) =>
        Assert.That(BotBrain.OnlySpeedSongOutOfCombat(gamebot, inCombat), Is.EqualTo(expected));

    [Test]
    public void TheCapIsTwoMinutes() =>
        Assert.That(AutonomousBotGroupCoordinator.BuffHoldCapMilliseconds, Is.EqualTo(120_000));

    // idleTick, lastCastTick, now
    [TestCase(0L, 0L, 5_000L, false, TestName = "a caster that has not finished a scan is not settled")]
    [TestCase(1_000L, 0L, 5_000L, true, TestName = "a scan that found nothing, no cast since: settled")]
    [TestCase(1_000L, 1_000L, 5_000L, false, TestName = "a cast at the same moment is not settled")]
    [TestCase(1_000L, 3_000L, 5_000L, false, TestName = "a cast after the last empty scan: more may follow")]
    [TestCase(1_000L, 500L, 61_000L, true, TestName = "an empty scan still counts for a minute")]
    [TestCase(1_000L, 500L, 61_001L, false, TestName = "an old empty scan no longer counts")]
    public void ACasterIsSettledAfterAnEmptyScanAndNoCastSince(long idle, long cast, long now, bool expected) =>
        Assert.That(BotBrain.BuffsSettled(idle, cast, now), Is.EqualTo(expected));
}
