using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// The keep chat must react only to a real frontier keep capture by a lord kill, and only for
    /// the two player realms involved. Towers, battlegrounds, relic keeps and portal keeps are not
    /// announced by this chat.
    /// </summary>
    [TestFixture]
    public class UT_KeepCaptureChat
    {
        [Test]
        public void ARealFrontierKeepCaptureIsAnnounced()
        {
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Albion, eRealm.Midgard, false, false, false, false), Is.True);
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Midgard, eRealm.Hibernia, false, false, false, false), Is.True);
        }

        [Test]
        public void SameRealmOrUnknownRealmIsNotAnnounced()
        {
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Albion, eRealm.Albion, false, false, false, false), Is.False);
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.None, eRealm.Midgard, false, false, false, false), Is.False);
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Albion, eRealm.None, false, false, false, false), Is.False);
        }

        [Test]
        public void RelicPortalTowerAndBattlegroundAreNotAnnounced()
        {
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Albion, eRealm.Midgard, true, false, false, false), Is.False);
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Albion, eRealm.Midgard, false, true, false, false), Is.False);
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Albion, eRealm.Midgard, false, false, true, false), Is.False);
            Assert.That(KeepCaptureChat.ShouldAnnounce(eRealm.Albion, eRealm.Midgard, false, false, false, true), Is.False);
        }

        [Test]
        public void TokensAreFilledAndTheKeepPrefixIsRemoved()
        {
            string capture = KeepCaptureChat.Format(
                "{keep} is ours, {realm}! {winnerRealm} took it from {loserRealm}.",
                eRealm.Albion, eRealm.Midgard, eRealm.Albion, "keep Caer Benowyc");
            Assert.That(capture, Is.EqualTo("Caer Benowyc is ours, Albion! Albion took it from Midgard."));

            string loss = KeepCaptureChat.Format(
                "{realm} lost {keep} to {winnerRealm}.",
                eRealm.Midgard, eRealm.Midgard, eRealm.Albion, "keep Caer Benowyc");
            Assert.That(loss, Is.EqualTo("Midgard lost Caer Benowyc to Albion."));
        }

        [Test]
        public void PoolDrawingReturnsDistinctLinesAndCapsAtThePoolSize()
        {
            string[] pool = { "a", "b", "c" };

            var two = KeepCaptureChat.DrawPool(pool, 2);
            Assert.That(two, Has.Count.EqualTo(2));
            Assert.That(two, Is.Unique);
            Assert.That(two, Is.SubsetOf(pool));

            var capped = KeepCaptureChat.DrawPool(pool, 10);
            Assert.That(capped, Has.Count.EqualTo(3));
            Assert.That(capped, Is.EquivalentTo(pool));

            Assert.That(KeepCaptureChat.DrawPool(Array.Empty<string>(), 2), Is.Empty);
        }

        [Test]
        public void TheEmbeddedDefaultJsonHasTheFourPoolsAndOnlyKnownTokens()
        {
            var assembly = typeof(KeepCaptureChat).Assembly;
            string resource = assembly.GetManifestResourceNames()
                .Single(name => name.EndsWith("keep-chat.json", StringComparison.OrdinalIgnoreCase));
            using Stream stream = assembly.GetManifestResourceStream(resource);
            using JsonDocument document = JsonDocument.Parse(stream);
            JsonElement root = document.RootElement;

            Assert.That(root.GetProperty("version").GetInt32(), Is.EqualTo(1));
            Assert.That(root.GetProperty("minBots").GetInt32(), Is.GreaterThan(0));
            Assert.That(root.GetProperty("maxBots").GetInt32(), Is.GreaterThanOrEqualTo(root.GetProperty("minBots").GetInt32()));
            Assert.That(root.GetProperty("minDelayMs").GetInt32(), Is.GreaterThanOrEqualTo(0));
            Assert.That(root.GetProperty("maxDelayMs").GetInt32(), Is.GreaterThanOrEqualTo(root.GetProperty("minDelayMs").GetInt32()));
            Assert.That(root.GetProperty("queueGapMs").GetInt32(), Is.GreaterThanOrEqualTo(0));

            JsonElement pools = root.GetProperty("pools");
            string[] allowed = { "keep", "realm", "winnerRealm", "loserRealm" };
            foreach (string poolName in new[] { "capture", "loss", "king_capture", "king_loss" })
            {
                Assert.That(pools.TryGetProperty(poolName, out JsonElement lines), Is.True, poolName);
                Assert.That(lines.ValueKind, Is.EqualTo(JsonValueKind.Array), poolName);
                Assert.That(lines.GetArrayLength(), Is.GreaterThan(0), poolName);
                foreach (JsonElement line in lines.EnumerateArray())
                {
                    string text = line.GetString();
                    Assert.That(text, Is.Not.Null.And.Not.Empty, poolName);
                    foreach (Match match in Regex.Matches(text, @"\{([A-Za-z]+)\}"))
                        Assert.That(allowed, Does.Contain(match.Groups[1].Value), $"{poolName}: {match.Value}");
                }
            }
        }
    }
}
