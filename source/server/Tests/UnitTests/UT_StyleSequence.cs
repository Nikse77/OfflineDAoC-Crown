using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS;
using DOL.GS.Styles;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-30: the SEQ window talks to the server with the style and spell
    /// InternalIDs sent in the 0x16 skill list, not with names. Styles use bare IDs,
    /// spells use the p prefix. These tests pin the sync/persistence format, the
    /// six-step limit and the name/ID parsing rules.
    /// The live combat behaviour is checked in the game.
    /// </summary>
    [TestFixture]
    public class UT_StyleSequence
    {
        [Test]
        public void TheSyncLineAlwaysHasTenEntries()
        {
            List<StyleSequenceStep>[] sequences = StyleSequenceCodec.CreateEmpty();
            sequences[0].AddRange(Styles(100, 200));
            sequences[2].Add(StyleSequenceStep.Style(300));

            Assert.That(StyleSequenceCodec.Serialize(sequences),
                Is.EqualTo("1:100,200;2:;3:300;4:;5:;6:;7:;8:;9:;10:"));
            Assert.That(StyleSequenceCodec.FormatSyncLine(sequences),
                Is.EqualTo("@@SEQ 1:100,200;2:;3:300;4:;5:;6:;7:;8:;9:;10:"));
        }

        [Test]
        public void SpellStepsUseThePPrefix()
        {
            List<StyleSequenceStep>[] sequences = StyleSequenceCodec.CreateEmpty();
            sequences[0].AddRange(new[]
            {
                StyleSequenceStep.Style(1204),
                StyleSequenceStep.Spell(5310),
                StyleSequenceStep.Style(1207),
            });

            Assert.That(StyleSequenceCodec.Serialize(sequences),
                Is.EqualTo("1:1204,p5310,1207;2:;3:;4:;5:;6:;7:;8:;9:;10:"));
            Assert.That(StyleSequenceCodec.FormatSyncLine(sequences),
                Is.EqualTo("@@SEQ 1:1204,p5310,1207;2:;3:;4:;5:;6:;7:;8:;9:;10:"));
        }

        [Test]
        public void TheFullSyncLineStaysWithinAReasonableChatPacket()
        {
            List<StyleSequenceStep>[] sequences = StyleSequenceCodec.CreateEmpty();

            for (int i = 0; i < PlayerStyleSequence.MaxSequences; i++)
            {
                for (int j = 0; j < PlayerStyleSequence.MaxStepsPerSequence; j++)
                    sequences[i].Add(StyleSequenceStep.Spell(65535 - j));
            }

            string line = StyleSequenceCodec.FormatSyncLine(sequences);

            Assert.That(line.Length, Is.LessThan(512));
            Assert.That(line, Does.StartWith("@@SEQ 1:p65535,"));
        }

        [Test]
        public void ASavedIdTheCharacterNoLongerKnowsIsStillSent()
        {
            List<StyleSequenceStep>[] sequences = StyleSequenceCodec.CreateEmpty();
            sequences[0].Add(StyleSequenceStep.Style(9999));
            sequences[0].Add(StyleSequenceStep.Spell(9998));

            List<StyleSequenceStep>[] reloaded = StyleSequenceCodec.Deserialize(StyleSequenceCodec.Serialize(sequences));

            Assert.That(reloaded[0], Is.EqualTo(new[]
            {
                StyleSequenceStep.Style(9999),
                StyleSequenceStep.Spell(9998),
            }));
            Assert.That(StyleSequenceCodec.FormatSyncLine(reloaded),
                Does.StartWith("@@SEQ 1:9999,p9998;2:;"));
        }

        [Test]
        public void DeserializeCapsEachSequenceAtSixSteps()
        {
            List<StyleSequenceStep>[] sequences = StyleSequenceCodec.Deserialize(
                "1:10,p20,30,p40,50,60,70,80;2:;3:;4:;5:;6:;7:;8:;9:;10:");

            Assert.That(sequences[0], Is.EqualTo(new[]
            {
                StyleSequenceStep.Style(10),
                StyleSequenceStep.Spell(20),
                StyleSequenceStep.Style(30),
                StyleSequenceStep.Spell(40),
                StyleSequenceStep.Style(50),
                StyleSequenceStep.Style(60),
            }));
        }

        [Test]
        public void DeserializeIgnoresMalformedEntries()
        {
            List<StyleSequenceStep>[] sequences = StyleSequenceCodec.Deserialize(
                "0:1;1:100,abc,p,200;11:300;2:p400;garbage;3:500,p600,700,800,900,1000,1100");

            Assert.That(sequences[0], Is.EqualTo(Styles(100, 200)));
            Assert.That(sequences[1], Is.EqualTo(new[] { StyleSequenceStep.Spell(400) }));
            Assert.That(sequences[2], Is.EqualTo(new[]
            {
                StyleSequenceStep.Style(500),
                StyleSequenceStep.Spell(600),
                StyleSequenceStep.Style(700),
                StyleSequenceStep.Style(800),
                StyleSequenceStep.Style(900),
                StyleSequenceStep.Style(1000),
            }));
        }

        [Test]
        public void TheIdParserAcceptsKnownStyleAndSpellIds()
        {
            HashSet<int> knownStyles = new() { 100, 200 };
            HashSet<int> knownSpells = new() { 5310, 5311 };

            Assert.That(StyleSequenceParser.TryParseIds("100, p5310, 200", knownStyles, knownSpells,
                out List<StyleSequenceStep> steps, out string error), Is.True, error);
            Assert.That(steps, Is.EqualTo(new[]
            {
                StyleSequenceStep.Style(100),
                StyleSequenceStep.Spell(5310),
                StyleSequenceStep.Style(200),
            }));
        }

        [Test]
        public void TheIdParserRejectsUnknownStyleAndSpellIds()
        {
            HashSet<int> knownStyles = new() { 100 };
            HashSet<int> knownSpells = new() { 5310 };

            Assert.That(StyleSequenceParser.TryParseIds("100, 300", knownStyles, knownSpells,
                out _, out string styleError), Is.False);
            Assert.That(styleError, Does.Contain("300"));

            Assert.That(StyleSequenceParser.TryParseIds("p5310, p9999", knownStyles, knownSpells,
                out _, out string spellError), Is.False);
            Assert.That(spellError, Does.Contain("p9999"));
        }

        [Test]
        public void TheIdParserEnforcesTheSixStepLimit()
        {
            HashSet<int> knownStyles = new() { 1, 2, 3, 4, 5, 6, 7 };
            HashSet<int> knownSpells = new() { 10 };

            Assert.That(StyleSequenceParser.TryParseIds("1,2,3,p10,4,5", knownStyles, knownSpells, out _, out _), Is.True);
            Assert.That(StyleSequenceParser.TryParseIds("1,2,3,4,5,6,7", knownStyles, knownSpells,
                out _, out string error), Is.False);
            Assert.That(error, Does.Contain("at most 6"));
        }

        [Test]
        public void TheIdParserRejectsMalformedIds()
        {
            HashSet<int> knownStyles = new() { 1, 2 };
            HashSet<int> knownSpells = new() { 10 };

            Assert.That(StyleSequenceParser.TryParseIds("1, abc", knownStyles, knownSpells,
                out _, out string error), Is.False);
            Assert.That(error, Does.Contain("abc"));

            Assert.That(StyleSequenceParser.TryParseIds("1, p", knownStyles, knownSpells,
                out _, out error), Is.False);
            Assert.That(error, Does.Contain("'p'"));

            Assert.That(StyleSequenceParser.TryParseIds("1, 0", knownStyles, knownSpells,
                out _, out error), Is.False);
            Assert.That(error, Does.Contain("0"));

            Assert.That(StyleSequenceParser.TryParseIds("1, -2", knownStyles, knownSpells,
                out _, out error), Is.False);
            Assert.That(error, Does.Contain("-2"));

            Assert.That(StyleSequenceParser.TryParseIds("1, p65536", knownStyles, knownSpells,
                out _, out error), Is.False);
            Assert.That(error, Does.Contain("p65536"));
        }

        [Test]
        public void MeleeActionsOnlyStopSequencesWithAStyle()
        {
            List<StyleSequenceStep> spellsOnly = new()
            {
                StyleSequenceStep.Spell(5310),
                StyleSequenceStep.Spell(5311),
            };
            List<StyleSequenceStep> mixed = new()
            {
                StyleSequenceStep.Spell(5310),
                StyleSequenceStep.Style(1204),
            };
            List<StyleSequenceStep> stylesOnly = new()
            {
                StyleSequenceStep.Style(1204),
                StyleSequenceStep.Style(1207),
            };

            Assert.Multiple(() =>
            {
                Assert.That(StyleSequenceRules.ManualStyleStopsSequence(spellsOnly), Is.False);
                Assert.That(StyleSequenceRules.AttackModeStopsSequence(spellsOnly), Is.False);
                Assert.That(StyleSequenceRules.ManualStyleStopsSequence(mixed), Is.True);
                Assert.That(StyleSequenceRules.AttackModeStopsSequence(mixed), Is.True);
                Assert.That(StyleSequenceRules.ManualStyleStopsSequence(stylesOnly), Is.True);
                Assert.That(StyleSequenceRules.AttackModeStopsSequence(stylesOnly), Is.True);
            });
        }

        [Test]
        public void TheNameParserKeepsNamesWithSpaces()
        {
            Assert.That(StyleSequenceParser.TryParseNames("Amethyst Slash, Minor Heal",
                out List<string> names, out string error), Is.True, error);
            Assert.That(names, Is.EqualTo(new[] { "Amethyst Slash", "Minor Heal" }));
        }

        [Test]
        public void TheNameParserEnforcesTheSixStepLimit()
        {
            Assert.That(StyleSequenceParser.TryParseNames("a,b,c,d,e,f,g", out _, out string error), Is.False);
            Assert.That(error, Does.Contain("at most 6"));
        }

        [Test]
        public void TheMatcherUsesExactThenPartialStyleNames()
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
        public void TheMatcherRejectsAmbiguousAndUnknownStyleNames()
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

        [Test]
        public void TheSpellMatcherChoosesTheHighestKnownRank()
        {
            Spell minorFive = MakeSpell(1, 5310, "Minor Heal", 5);
            Spell minorTen = MakeSpell(2, 5311, "Minor Heal", 10);
            Spell greater = MakeSpell(3, 5312, "Greater Heal", 20);

            Assert.That(StyleSequenceSpellMatcher.TryResolve(new[] { minorFive, minorTen, greater },
                "minor heal", out Spell exact, out string error), Is.True, error);
            Assert.That(exact.InternalID, Is.EqualTo(5311));

            Assert.That(StyleSequenceSpellMatcher.TryResolve(new[] { minorFive, minorTen, greater },
                "greater", out Spell partial, out error), Is.True, error);
            Assert.That(partial.InternalID, Is.EqualTo(5312));
        }

        [Test]
        public void TheSpellMatcherRejectsAmbiguousNames()
        {
            Spell minor = MakeSpell(1, 5310, "Minor Heal", 5);
            Spell greater = MakeSpell(2, 5311, "Greater Heal", 10);

            Assert.That(StyleSequenceSpellMatcher.TryResolve(new[] { minor, greater },
                "heal", out _, out string ambiguous), Is.False);
            Assert.That(ambiguous, Does.Contain("Minor Heal").And.Contain("Greater Heal"));
        }

        [Test]
        public void AStyleNameWinsOverASpellWithTheSameName()
        {
            Style style = MakeStyle(1, 101, "Minor Heal");
            Spell spell = MakeSpell(1, 5310, "Minor Heal", 10);

            Assert.That(StyleSequenceResolver.TryResolve(new[] { style }, new[] { spell },
                "Minor Heal", out StyleSequenceStep step, out string error), Is.True, error);
            Assert.That(step, Is.EqualTo(StyleSequenceStep.Style(101)));
        }

        [Test]
        public void ASpellIsUsedWhenNoStyleMatches()
        {
            Spell spell = MakeSpell(1, 5310, "Minor Heal", 10);

            Assert.That(StyleSequenceResolver.TryResolve(System.Array.Empty<Style>(), new[] { spell },
                "minor", out StyleSequenceStep step, out string error), Is.True, error);
            Assert.That(step, Is.EqualTo(StyleSequenceStep.Spell(5310)));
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

            character.SerializedStyleSequences = "1:100,p5310;2:;";

            Assert.That(character.SerializedStyleSequences, Is.EqualTo("1:100,p5310;2:;"));
        }

        private static List<StyleSequenceStep> Styles(params int[] ids) =>
            ids.Select(StyleSequenceStep.Style).ToList();

        private static Style MakeStyle(int id, int internalId, string name) =>
            new(new DbStyle
            {
                ID = id,
                StyleID = internalId,
                Name = name,
                Icon = 1,
                SpecLevelRequirement = 1,
            }, null);

        private static Spell MakeSpell(int spellId, int internalId, string name, byte level) =>
            new(new DbSpell
            {
                SpellID = spellId,
                TooltipId = (ushort)internalId,
                Name = name,
                Type = "Heal",
                Target = "Self",
                Power = 0,
                CastTime = 0,
            }, level);
    }
}
