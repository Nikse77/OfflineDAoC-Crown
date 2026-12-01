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
    /// spells use the p prefix and the optional backup uses the b prefix. These tests pin
    /// the sync/persistence format, the six-step limit, the name/ID parsing rules and the
    /// backup selection rule.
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
        public void TheFullSyncLineWithBackupsStaysWithinAReasonableChatPacket()
        {
            List<StyleSequenceStep>[] sequences = StyleSequenceCodec.CreateEmpty();

            for (int i = 0; i < PlayerStyleSequence.MaxSequences; i++)
            {
                // At least one style step is required for a backup. The other five
                // steps use the longest spell tokens to measure the worst valid line.
                sequences[i].Add(StyleSequenceStep.Style(65529));

                for (int j = 0; j < PlayerStyleSequence.MaxStepsPerSequence - 1; j++)
                    sequences[i].Add(StyleSequenceStep.Spell(65535 - j));

                sequences[i].Add(StyleSequenceStep.Backup(65530));
            }

            string line = StyleSequenceCodec.FormatSyncLine(sequences);

            Assert.That(line.Length, Is.LessThan(512));
            Assert.That(line, Does.StartWith("@@SEQ 1:65529,"));
            Assert.That(line, Does.Contain(",b65530;2:"));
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
        public void TheSyncLineWritesTheBackupLast()
        {
            List<StyleSequenceStep>[] sequences = StyleSequenceCodec.CreateEmpty();
            sequences[0].AddRange(new[]
            {
                StyleSequenceStep.Backup(1300),
                StyleSequenceStep.Style(1204),
                StyleSequenceStep.Spell(5310),
                StyleSequenceStep.Style(1207),
            });

            Assert.That(StyleSequenceCodec.Serialize(sequences),
                Is.EqualTo("1:1204,p5310,1207,b1300;2:;3:;4:;5:;6:;7:;8:;9:;10:"));
            Assert.That(StyleSequenceCodec.FormatSyncLine(sequences),
                Is.EqualTo("@@SEQ 1:1204,p5310,1207,b1300;2:;3:;4:;5:;6:;7:;8:;9:;10:"));
        }

        [Test]
        public void DeserializeReadsTheBackupFromAnyPositionAndWritesItLast()
        {
            List<StyleSequenceStep>[] sequences = StyleSequenceCodec.Deserialize(
                "1:b1300,1204,p5310;2:1204,1300;3:p5310,b1300;4:;5:;6:;7:;8:;9:;10:");

            Assert.That(sequences[0], Is.EqualTo(new[]
            {
                StyleSequenceStep.Style(1204),
                StyleSequenceStep.Spell(5310),
                StyleSequenceStep.Backup(1300),
            }));
            Assert.That(sequences[1], Is.EqualTo(Styles(1204, 1300)),
                "old sequences without a backup stay valid");
            Assert.That(sequences[2], Is.EqualTo(new[] { StyleSequenceStep.Spell(5310) }),
                "a backup without a style step is ignored");
        }

        [Test]
        public void DeserializeCapsTheSixStepsButKeepsTheBackup()
        {
            List<StyleSequenceStep>[] sequences = StyleSequenceCodec.Deserialize(
                "1:10,20,30,40,50,60,70,b80;2:;3:;4:;5:;6:;7:;8:;9:;10:");

            Assert.That(sequences[0], Is.EqualTo(new[]
            {
                StyleSequenceStep.Style(10),
                StyleSequenceStep.Style(20),
                StyleSequenceStep.Style(30),
                StyleSequenceStep.Style(40),
                StyleSequenceStep.Style(50),
                StyleSequenceStep.Style(60),
                StyleSequenceStep.Backup(80),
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
        public void TheIdParserAcceptsOneBackupStyleAndWritesItLast()
        {
            HashSet<int> knownStyles = new() { 100, 200, 1300 };
            HashSet<int> knownSpells = new() { 5310 };

            Assert.That(StyleSequenceParser.TryParseIds("100, b1300, p5310, 200", knownStyles, knownSpells,
                out List<StyleSequenceStep> steps, out string error), Is.True, error);
            Assert.That(steps, Is.EqualTo(new[]
            {
                StyleSequenceStep.Style(100),
                StyleSequenceStep.Spell(5310),
                StyleSequenceStep.Style(200),
                StyleSequenceStep.Backup(1300),
            }));
        }

        [Test]
        public void TheBackupDoesNotCountAmongTheSixSteps()
        {
            HashSet<int> knownStyles = new() { 1, 2, 3, 4, 5, 6, 7, 1300 };
            HashSet<int> knownSpells = new();

            Assert.That(StyleSequenceParser.TryParseIds("1,2,3,4,5,6,b1300", knownStyles, knownSpells,
                out List<StyleSequenceStep> steps, out string error), Is.True, error);
            Assert.That(steps.Count, Is.EqualTo(7));
            Assert.That(steps[^1], Is.EqualTo(StyleSequenceStep.Backup(1300)));

            Assert.That(StyleSequenceParser.TryParseIds("1,2,3,4,5,6,7,b1300", knownStyles, knownSpells,
                out _, out string limitError), Is.False);
            Assert.That(limitError, Does.Contain("at most 6"));
        }

        [Test]
        public void TheIdParserRejectsMoreThanOneBackup()
        {
            HashSet<int> knownStyles = new() { 100, 1300, 1400 };
            HashSet<int> knownSpells = new();

            Assert.That(StyleSequenceParser.TryParseIds("100, b1300, b1400", knownStyles, knownSpells,
                out _, out string error), Is.False);
            Assert.That(error, Does.Contain("at most one backup"));
        }

        [Test]
        public void TheIdParserRejectsABackupInASpellOnlySequence()
        {
            HashSet<int> knownStyles = new() { 1300 };
            HashSet<int> knownSpells = new() { 5310 };

            Assert.That(StyleSequenceParser.TryParseIds("p5310, b1300", knownStyles, knownSpells,
                out _, out string spellsError), Is.False);
            Assert.That(spellsError, Does.Contain("requires at least one style"));

            Assert.That(StyleSequenceParser.TryParseIds("b1300", knownStyles, knownSpells,
                out _, out string backupOnlyError), Is.False);
            Assert.That(backupOnlyError, Does.Contain("requires at least one style"));
        }

        [Test]
        public void TheIdParserRejectsAnUnknownBackupStyle()
        {
            HashSet<int> knownStyles = new() { 100 };
            HashSet<int> knownSpells = new();

            Assert.That(StyleSequenceParser.TryParseIds("100, b9999", knownStyles, knownSpells,
                out _, out string error), Is.False);
            Assert.That(error, Does.Contain("Unknown backup style ID").And.Contain("9999"));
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
        public void TheBackupIsUsedOnlyWhenTheStepStyleCannotBeUsed()
        {
            Style primary = MakeStyle(1, 101, "Side Slash");
            Style backup = MakeStyle(2, 102, "Taunt");

            Assert.Multiple(() =>
            {
                Assert.That(StyleSequenceRules.BackupWasUsed(primary, backup, backup,
                    eAttackResult.HitStyle), Is.True);
                Assert.That(StyleSequenceRules.BackupWasUsed(primary, backup, backup,
                    eAttackResult.Parried), Is.True);
                Assert.That(StyleSequenceRules.BackupWasUsed(primary, backup, primary,
                    eAttackResult.HitStyle), Is.False, "the step style succeeded");
                Assert.That(StyleSequenceRules.BackupWasUsed(primary, backup, backup,
                    eAttackResult.HitUnstyled), Is.False, "the backup could not execute");
                Assert.That(StyleSequenceRules.BackupWasUsed(primary, null, backup,
                    eAttackResult.HitStyle), Is.False, "no sequence backup is configured");
            });
        }

        [Test]
        public void TheBackupStopMessageNamesTheStepStyleAndTheBackup() =>
            Assert.That(StyleSequenceRules.BackupUsedStopReason(
                    MakeStyle(1, 101, "Side Slash"), MakeStyle(2, 102, "Taunt")),
                Is.EqualTo("Side Slash not usable, backup Taunt used."));

        [Test]
        public void ABackupIsNeverAStyleStep()
        {
            List<StyleSequenceStep> backupOnly = new() { StyleSequenceStep.Backup(102) };
            List<StyleSequenceStep> stylesAndBackup = new()
            {
                StyleSequenceStep.Style(101),
                StyleSequenceStep.Backup(102),
            };

            Assert.Multiple(() =>
            {
                Assert.That(StyleSequenceRules.HasStyle(backupOnly), Is.False);
                Assert.That(StyleSequenceRules.HasStyle(stylesAndBackup), Is.True);
                Assert.That(StyleSequenceRules.WithoutBackup(stylesAndBackup),
                    Is.EqualTo(new[] { StyleSequenceStep.Style(101) }));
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
