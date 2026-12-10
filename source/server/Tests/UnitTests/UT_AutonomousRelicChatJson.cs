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
    /// The relic chat reads relic-chat.json from the server directory, but the repository copy is
    /// embedded in GameServer.dll so a fresh install can write the default if the file is missing.
    /// This test keeps that embedded resource valid and limited to the tokens the chat fills.
    /// </summary>
    [TestFixture]
    public class UT_AutonomousRelicChatJson
    {
        [Test]
        public void TheEmbeddedRelicChatJsonIsValidAndUsesOnlyKnownTokens()
        {
            var assembly = typeof(AutonomousRelicChat).Assembly;
            string resource = assembly.GetManifestResourceNames()
                .Single(name => name.EndsWith("relic-chat.json", StringComparison.OrdinalIgnoreCase));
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
            string[] expectedPools =
            {
                "capture_stolen", "capture_mounted", "loss_stolen", "loss_mounted",
                "observer_stolen", "observer_mounted",
                "king_capture_stolen", "king_capture_mounted", "king_loss_stolen", "king_loss_mounted",
                "king_observer_stolen", "king_observer_mounted",
            };
            foreach (string poolName in expectedPools)
                Assert.That(pools.TryGetProperty(poolName, out _), Is.True, poolName);

            string[] allowed =
            {
                "relic", "relicType", "realm", "loserRealm", "loserKeep",
                "capturerRealm", "capturer", "carrier", "destinationKeep",
            };
            foreach (JsonProperty pool in pools.EnumerateObject())
            {
                Assert.That(pool.Value.ValueKind, Is.EqualTo(JsonValueKind.Array), pool.Name);
                Assert.That(pool.Value.GetArrayLength(), Is.GreaterThan(0), pool.Name);
                foreach (JsonElement line in pool.Value.EnumerateArray())
                {
                    string text = line.GetString();
                    Assert.That(text, Is.Not.Null.And.Not.Empty, pool.Name);
                    foreach (Match match in Regex.Matches(text, @"\{([A-Za-z]+)\}"))
                        Assert.That(allowed, Does.Contain(match.Groups[1].Value), $"{pool.Name}: {match.Value}");
                }
            }
        }
    }
}
