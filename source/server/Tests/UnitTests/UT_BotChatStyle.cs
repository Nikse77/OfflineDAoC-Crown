using System;
using System.IO;
using System.Linq;
using DOL.Database;
using DOL.Database.Handlers;
using DOL.GS;
using NUnit.Framework;
using OfflineDaoc.BotChat;

namespace DOL.UnitTests
{
    /// <summary>
    /// The shared chat-style contract: four allowed values, a 40/20/20/20 weighted assignment, and
    /// the exact FNV-1a 32 bit hash that makes the assignment stable across the server and dashboard.
    /// </summary>
    [TestFixture]
    public class UT_BotChatStyle
    {
        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        [TestCase("unknown")]
        public void MissingOrUnknownStyleFallsBackToVeteran(string style) =>
            Assert.That(BotChatStyle.Normalize(style), Is.EqualTo(BotChatStyle.Veteran));

        [TestCase("VETERAN", BotChatStyle.Veteran)]
        [TestCase("Newbie", BotChatStyle.Newbie)]
        [TestCase(" joker ", BotChatStyle.Joker)]
        [TestCase("GRUMPY", BotChatStyle.Grumpy)]
        public void ValidStyleIsTrimmedAndLowered(string input, string expected) =>
            Assert.That(BotChatStyle.Normalize(input), Is.EqualTo(expected));

        [Test]
        public void TheAllowedValuesAndWeightsAreTheDocumentedOnes()
        {
            Assert.That(BotChatStyle.All, Is.EquivalentTo(new[]
            {
                BotChatStyle.Veteran, BotChatStyle.Newbie, BotChatStyle.Joker, BotChatStyle.Grumpy,
            }));
            Assert.That(BotChatStyle.Weights[BotChatStyle.Veteran], Is.EqualTo(40));
            Assert.That(BotChatStyle.Weights[BotChatStyle.Newbie], Is.EqualTo(20));
            Assert.That(BotChatStyle.Weights[BotChatStyle.Joker], Is.EqualTo(20));
            Assert.That(BotChatStyle.Weights[BotChatStyle.Grumpy], Is.EqualTo(20));
            Assert.That(BotChatStyle.Weights.Values.Sum(), Is.EqualTo(100));
        }

        [Test]
        public void Fnv1a32MatchesThePublishedVectorAndFromNameIsCaseInsensitive()
        {
            Assert.That(BotChatStyle.Fnv1a32("hello"), Is.EqualTo(0x4F9F2CABu));
            Assert.That(BotChatStyle.FromName("ALPHA"), Is.EqualTo(BotChatStyle.FromName(" alpha ")));
            Assert.That(BotChatStyle.FromName("ALPHA"), Is.EqualTo(BotChatStyle.Joker));
        }

        [Test]
        public void TenThousandNamesProduceTheDocumentedShares()
        {
            var counts = Enumerable.Range(0, 10_000)
                .Select(index => BotChatStyle.FromName($"Bot{index:00000}"))
                .GroupBy(style => style)
                .ToDictionary(group => group.Key, group => group.Count());

            Assert.That(counts[BotChatStyle.Veteran], Is.EqualTo(4031));
            Assert.That(counts[BotChatStyle.Newbie], Is.EqualTo(1986));
            Assert.That(counts[BotChatStyle.Joker], Is.EqualTo(1989));
            Assert.That(counts[BotChatStyle.Grumpy], Is.EqualTo(1994));
        }

        [Test]
        public void TheRecordAliasNormalizesBothDirectionsWithoutTouchingOtherColumns()
        {
            var record = new OfflineWorldBotRecord { Name = "StyleAlias", chat_style = "JOKER" };
            Assert.That(record.ChatStyle, Is.EqualTo(BotChatStyle.Joker));

            record.chat_style = "not-a-style";
            Assert.That(record.ChatStyle, Is.EqualTo(BotChatStyle.Veteran));

            record.ChatStyle = "GRUMPY";
            Assert.That(record.chat_style, Is.EqualTo(BotChatStyle.Grumpy));
            Assert.That(record.Name, Is.EqualTo("StyleAlias"));
        }

        [Test]
        public void TheChatStyleColumnSurvivesARealSqliteSaveAndReload()
        {
            string path = Path.Combine(Path.GetTempPath(), "daoc-chat-style-" + Guid.NewGuid().ToString("N") + ".sqlite3");
            try
            {
                var database = new SqliteObjectDatabase($"Data Source={path};Version=3;Pooling=False;");
                database.RegisterDataObject(typeof(OfflineWorldBotRecord));
                var record = new OfflineWorldBotRecord { Name = "ChatStyleRoundTrip", chat_style = BotChatStyle.Joker };
                Assert.That(database.AddObject(record), Is.True);

                OfflineWorldBotRecord reloaded = database.SelectAllObjects<OfflineWorldBotRecord>().Single();
                Assert.That(reloaded.chat_style, Is.EqualTo(BotChatStyle.Joker));
                Assert.That(reloaded.ChatStyle, Is.EqualTo(BotChatStyle.Joker));
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }
    }
}
