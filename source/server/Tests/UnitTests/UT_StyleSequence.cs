using System.Collections.Generic;
using DOL.Database;
using DOL.GS;
using DOL.GS.Styles;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-30: the SEQ window talks to the server with the style InternalID
    /// sent in the 0x16 skill list, not with style names. These tests pin the exact
    /// sync/persistence format, the six-style limit and the name/ID parsing rules.
    /// The live combat behaviour is checked in the game.
    /// </summary>
    [TestFixture]
    public class UT_StyleSequence
    {
        [Test]
        public void TheSyncLineAlwaysHasTenEntries()
        {
            List<int>[] sequences = StyleSequenceCodec.CreateEmpty();
            sequences[0].AddRange(new[] { 100, 200 });
            sequences[2].Add(300);

            Assert.That(StyleSequenceCodec.Serialize(sequences),
                Is.EqualTo("1:100,200;2:;3:300;4:;5:;6:;7:;8:;9:;10:"));
            Assert.That(StyleSequenceCodec.FormatSyncLine(sequences),
                Is.EqualTo("@@SEQ 1:100,200;2:;3:300;4:;5:;6:;7:;8:;9:;10:"));
        }

        [Test]
        public void TheFullSyncLineStaysWithinAReasonableChatPacket()
        {
            List<int>[] sequences = StyleSequenceCodec.CreateEmpty();

            for (int i = 0; i < PlayerStyleSequence.MaxSequences; i++)
            {
                for (int j = 0; j < PlayerStyleSequence.MaxStylesPerSequence; j++)
                    sequences[i].Add(65535 - j);
            }

            string line = StyleSequenceCodec.FormatSyncLine(sequences);

            Assert.That(line.Length, Is.LessThan(512));
            Assert.That(line, Does.StartWith("@@SEQ 1:65535,"));
        }

        [Test]
        public void ASavedStyleTheCharacterNoLongerKnowsIsStillSent()
        {
            List<int>[] sequences = StyleSequenceCodec.CreateEmpty();
            sequences[0].Add(9999);

            List<int>[] reloaded = StyleSequenceCodec.Deserialize(StyleSequenceCodec.Serialize(sequences));

            Assert.That(reloaded[0], Is.EqualTo(new[] { 9999 }));
            Assert.That(StyleSequenceCodec.FormatSyncLine(reloaded),
                Does.StartWith("@@SEQ 1:9999;2:;"));
        }

        [Test]
        public void DeserializeCapsEachSequenceAtSixStyles()
        {
            List<int>[] sequences = StyleSequenceCodec.Deserialize(
                "1:10,20,30,40,50,60,70,80;2:;3:;4:;5:;6:;7:;8:;9:;10:");

            Assert.That(sequences[0], Is.EqualTo(new[] { 10, 20, 30, 40, 50, 60 }));
        }

        [Test]
        public void DeserializeIgnoresMalformedEntries()
        {
            List<int>[] sequences = StyleSequenceCodec.Deserialize(
                "0:1;1:100,abc,200;11:300;2:400;garbage;3:500,600,700,800,900,1000,1100");

            Assert.That(sequences[0], Is.EqualTo(new[] { 100, 200 }));
            Assert.That(sequences[1], Is.EqualTo(new[] { 400 }));
            Assert.That(sequences[2], Is.EqualTo(new[] { 500, 600, 700, 800, 900, 1000 }));
        }

        [Test]
        public void TheIdParserAcceptsOnlyKnownIds()
        {
            HashSet<int> knownIds = new() { 100, 200 };

            Assert.That(StyleSequenceParser.TryParseIds("100, 200", knownIds, out List<int> ids, out string error),
                Is.True, error);
            Assert.That(ids, Is.EqualTo(new[] { 100, 200 }));

            Assert.That(StyleSequenceParser.TryParseIds("100, 300", knownIds, out ids, out error), Is.False);
            Assert.That(error, Does.Contain("300"));
            Assert.That(ids, Is.Empty);
        }

        [Test]
        public void TheIdParserEnforcesTheSixStyleLimit()
        {
            HashSet<int> knownIds = new() { 1, 2, 3, 4, 5, 6, 7 };

            Assert.That(StyleSequenceParser.TryParseIds("1,2,3,4,5,6", knownIds, out _, out _), Is.True);
            Assert.That(StyleSequenceParser.TryParseIds("1,2,3,4,5,6,7", knownIds, out _, out string error), Is.False);
            Assert.That(error, Does.Contain("at most 6"));
        }

        [Test]
        public void TheIdParserRejectsMalformedIds()
        {
            HashSet<int> knownIds = new() { 1, 2 };

            Assert.That(StyleSequenceParser.TryParseIds("1, abc", knownIds, out _, out string error), Is.False);
            Assert.That(error, Does.Contain("abc"));

            Assert.That(StyleSequenceParser.TryParseIds("1, 0", knownIds, out _, out error), Is.False);
            Assert.That(error, Does.Contain("0"));

            Assert.That(StyleSequenceParser.TryParseIds("1, -2", knownIds, out _, out error), Is.False);
            Assert.That(error, Does.Contain("-2"));
        }

        [Test]
        public void TheNameParserKeepsNamesWithSpaces()
        {
            Assert.That(StyleSequenceParser.TryParseNames("Amethyst Slash, Side Slash",
                out List<string> names, out string error), Is.True, error);
            Assert.That(names, Is.EqualTo(new[] { "Amethyst Slash", "Side Slash" }));
        }

        [Test]
        public void TheNameParserEnforcesTheSixStyleLimit()
        {
            Assert.That(StyleSequenceParser.TryParseNames("a,b,c,d,e,f,g", out _, out string error), Is.False);
            Assert.That(error, Does.Contain("at most 6"));
        }

        [Test]
        public void TheMatcherUsesExactThenPartialNames()
        {
            Style[] styles =
            {
                MakeStyle(1, 101, "Amethyst Slash"),
                MakeStyle(2, 102, "Amethyst Strike"),
                MakeStyle(3, 103, "Side Slash"),
            };

            Assert.That(StyleSequenceMatcher.TryResolve(styles, "amethyst slash", out Style exact, out string error),
                Is.True, error);
            Assert.That(exact.InternalID, Is.EqualTo(101));

            Assert.That(StyleSequenceMatcher.TryResolve(styles, "side", out Style partial, out error),
                Is.True, error);
            Assert.That(partial.InternalID, Is.EqualTo(103));
        }

        [Test]
        public void TheMatcherRejectsAmbiguousAndUnknownNames()
        {
            Style[] styles =
            {
                MakeStyle(1, 101, "Amethyst Slash"),
                MakeStyle(2, 102, "Amethyst Strike"),
            };

            Assert.That(StyleSequenceMatcher.TryResolve(styles, "ameth", out _, out string ambiguous), Is.False);
            Assert.That(ambiguous, Does.Contain("Amethyst Slash").And.Contain("Amethyst Strike"));

            Assert.That(StyleSequenceMatcher.TryResolve(styles, "missing", out _, out string unknown), Is.False);
            Assert.That(unknown, Does.Contain("No style"));
        }

        [TestCase(eAttackResult.Missed, "missed")]
        [TestCase(eAttackResult.Parried, "was parried")]
        [TestCase(eAttackResult.Blocked, "was blocked")]
        [TestCase(eAttackResult.Evaded, "was evaded")]
        [TestCase(eAttackResult.Fumbled, "fumbled")]
        [TestCase(eAttackResult.HitUnstyled, "was not executed")]
        [TestCase(eAttackResult.TargetDead, "could not be executed (target dead)")]
        [TestCase(eAttackResult.NoValidTarget, "could not be executed (invalid target)")]
        public void TheStopReasonsCoverCombatResults(eAttackResult result, string expected) =>
            Assert.That(StyleSequenceOutcome.Describe(result), Is.EqualTo(expected));

        [Test]
        public void TheCharacterColumnDefaultsToEmpty()
        {
            DbCoreCharacter character = new();

            Assert.That(character.SerializedStyleSequences, Is.EqualTo(string.Empty));

            character.SerializedStyleSequences = "1:100;2:;";

            Assert.That(character.SerializedStyleSequences, Is.EqualTo("1:100;2:;"));
        }

        private static Style MakeStyle(int id, int internalId, string name) =>
            new(new DbStyle
            {
                ID = id,
                StyleID = internalId,
                Name = name,
                Icon = 1,
                SpecLevelRequirement = 1,
            }, null);
    }
}
