using DOL.AI.Brain;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-19: named monster mechanics pick bots like players ("i bot vanno equiparati ai player in questi casi"), and
    /// bots leave alone monsters they cannot hurt ("non devono prendere target inutili").
    /// </summary>
    [TestFixture]
    public class UT_NamedMobVictims
    {
        [Test]
        public void LiveHumanPlayersAndLiveBotsInTheWorldAreVictims()
        {
            Assert.Multiple(() =>
            {
                Assert.That(NamedMobVictims.Counts(true, true, true, false), Is.True, "a live human player");
                Assert.That(NamedMobVictims.Counts(true, true, false, true), Is.True, "a live bot, like a player");
                Assert.That(NamedMobVictims.Counts(false, true, true, false), Is.False, "dead");
                Assert.That(NamedMobVictims.Counts(true, false, false, true), Is.False, "not in the world");
                Assert.That(NamedMobVictims.Counts(true, true, false, false), Is.False, "neither a human player nor a bot (a GM, a monster)");
                Assert.That(NamedMobVictims.Counts(null), Is.False);
            });
        }

        [Test]
        public void TheSharedPickCoversEveryVictimEvenly()
        {
            Assert.Multiple(() =>
            {
                Assert.That(NamedMobVictims.PickIndex(4, 0.0), Is.EqualTo(0));
                Assert.That(NamedMobVictims.PickIndex(4, 0.26), Is.EqualTo(1));
                Assert.That(NamedMobVictims.PickIndex(4, 0.74), Is.EqualTo(2));
                Assert.That(NamedMobVictims.PickIndex(4, 0.9999), Is.EqualTo(3), "the last victim can be picked");
                Assert.That(NamedMobVictims.PickIndex(1, 0.5), Is.EqualTo(0), "a lone victim");
                Assert.That(NamedMobVictims.ClassId(null), Is.EqualTo(0));
            });
        }

        [Test]
        public void BotsLeaveSyssrosPitMonstersAlone()
        {
            Assert.Multiple(() =>
            {
                Assert.That(typeof(IUselessBotTarget).IsAssignableFrom(typeof(PitMonster)), Is.True,
                    "immune to every damage type but Essence");
                Assert.That(typeof(IUselessBotTarget).IsAssignableFrom(typeof(SyssroRuthless)), Is.False, "the boss itself");
                Assert.That(BotBrain.IsUselessTarget(null), Is.False);
            });
        }
    }
}
