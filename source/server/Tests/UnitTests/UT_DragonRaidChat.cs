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
    /// The dragon raid chat reacts to a finished raid with the raiding realm's bots and King.
    /// The repository copy of dragon-chat.json is embedded in GameServer.dll so a fresh install
    /// can write the default when the runtime file is missing.
    /// </summary>
    [TestFixture]
    public class UT_DragonRaidChat
    {
        [Test]
        public void TokensAreFilledForRealmAndDragon()
        {
            Assert.That(DragonRaidChat.Format("Victory for {realm}! {dragon} is slain.", eRealm.Midgard, "Gjalpinulva"),
                Is.EqualTo("Victory for Midgard! Gjalpinulva is slain."));
            Assert.That(DragonRaidChat.Format("People of {realm}, {dragon} still lives.", eRealm.Hibernia, "Cuuldurach"),
                Is.EqualTo("People of Hibernia, Cuuldurach still lives."));
        }

        [Test]
        public void PoolDrawingReturnsDistinctLinesAndCapsAtThePoolSize()
        {
            string[] pool = { "a", "b", "c" };

            var two = DragonRaidChat.DrawPool(pool, 2);
            Assert.That(two, Has.Count.EqualTo(2));
            Assert.That(two, Is.Unique);
            Assert.That(two, Is.SubsetOf(pool));

            var capped = DragonRaidChat.DrawPool(pool, 10);
            Assert.That(capped, Has.Count.EqualTo(3));
            Assert.That(capped, Is.EquivalentTo(pool));

            Assert.That(DragonRaidChat.DrawPool(Array.Empty<string>(), 2), Is.Empty);
        }

        [Test]
        public void TheEmbeddedDefaultJsonHasTheFourPoolsAndOnlyKnownTokens()
        {
            var assembly = typeof(DragonRaidChat).Assembly;
            string resource = assembly.GetManifestResourceNames()
                .Single(name => name.EndsWith("dragon-chat.json", StringComparison.OrdinalIgnoreCase));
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
            string[] allowed = { "dragon", "realm" };
            foreach (string poolName in new[] { "victory", "defeat", "king_victory", "king_defeat" })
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
