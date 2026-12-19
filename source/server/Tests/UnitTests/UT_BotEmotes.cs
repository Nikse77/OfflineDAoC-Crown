using DOL.GS;
using DOL.GS.PacketHandler;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Bots answer a player's emotes and fidget only after standing idle a while.</summary>
    [TestFixture]
    public class UT_BotEmotes
    {
        [TestCase(eEmote.Wave, eEmote.Wave)]
        [TestCase(eEmote.Bow, eEmote.Bow)]
        [TestCase(eEmote.Curtsey, eEmote.Bow)]
        [TestCase(eEmote.Salute, eEmote.Salute)]
        [TestCase(eEmote.Cheer, eEmote.Cheer)]
        [TestCase(eEmote.Hug, eEmote.Blush)]
        [TestCase(eEmote.Rude, eEmote.Shrug)]
        [TestCase(eEmote.Dance, eEmote.Laugh)]
        [TestCase(eEmote.Beckon, eEmote.Yes)]
        public void BotsAnswerEmotesInKind(eEmote emote, eEmote reply)
        {
            Assert.That(BotEmotes.ReplyTo(emote), Is.EqualTo(reply));
        }

        // Owner 2026-12-19: festive emotes and dances after a slain raid dragon; Midgard's bots also bang on their shields.
        [Test]
        public void ASlainDragonIsCelebratedWithFestiveEmotes() => Assert.Multiple(() =>
        {
            eEmote[] festive = [eEmote.Dance, eEmote.Cheer, eEmote.Victory, eEmote.Clap];
            for (int roll = 0; roll < 40; roll++)
            {
                Assert.That(festive, Does.Contain(BotEmotes.CelebrationEmote(eRealm.Albion, roll)));
                Assert.That(festive, Does.Contain(BotEmotes.CelebrationEmote(eRealm.Hibernia, roll)));
                Assert.That(new[] { eEmote.Dance, eEmote.Cheer, eEmote.Victory, eEmote.Clap, eEmote.BangOnShield },
                    Does.Contain(BotEmotes.CelebrationEmote(eRealm.Midgard, roll)));
            }
            Assert.That(BotEmotes.CelebrationEmote(eRealm.Albion, 0), Is.EqualTo(eEmote.Dance));
            Assert.That(BotEmotes.CelebrationEmote(eRealm.Midgard, 4), Is.EqualTo(eEmote.BangOnShield));
            Assert.That(BotEmotes.CelebrationEmote(eRealm.Albion, -3), Is.EqualTo(eEmote.Clap), "a negative roll is no crash");
        });

        [Test]
        public void BotsLetOtherEmotesPass()
        {
            Assert.That(BotEmotes.ReplyTo(eEmote.Ponder), Is.Null);
        }

        [Test]
        public void BotsFidgetOnlyAfterStandingIdle()
        {
            long still = 10_000;
            Assert.Multiple(() =>
            {
                Assert.That(BotEmotes.ShouldFidget(still + BotEmotes.IdleAfterMilliseconds - 1, still, 0), Is.False,
                    "not idle long enough");
                Assert.That(BotEmotes.ShouldFidget(still + BotEmotes.IdleAfterMilliseconds, still, 0), Is.True,
                    "idle long enough");
                Assert.That(BotEmotes.ShouldFidget(still + BotEmotes.IdleAfterMilliseconds, still, long.MaxValue), Is.False,
                    "the last fidget was too recent");
            });
        }

        [Test]
        public void EachBotWaitsItsOwnTwentySecondsPlusOrMinusThree()
        {
            var random = new System.Random(7);
            var draws = new System.Collections.Generic.HashSet<long>();
            for (int i = 0; i < 200; i++)
            {
                long wait = BotEmotes.DrawIdleAfter(random);
                Assert.That(wait, Is.InRange(17_000L, 23_000L));
                draws.Add(wait);
            }
            Assert.That(draws.Count, Is.GreaterThan(5), "the waits differ from bot to bot");
            Assert.That(BotEmotes.ShouldFidget(10_000 + 17_000, 10_000, 0, 17_000), Is.True);
            Assert.That(BotEmotes.ShouldFidget(10_000 + 17_000, 10_000, 0, 23_000), Is.False);
        }
    }
}
