using System;
using System.IO;
using System.Linq;
using DOL.GS;
using NUnit.Framework;
using OfflineDaoc.Configuration;

namespace DOL.UnitTests
{
    /// <summary>
    /// Battlegrounds as the fourth bot goal (owner, 2026-10-07): brackets by level only, 0% by default,
    /// never for level 50, and battleground slots only for bots whose level has a bracket.
    /// </summary>
    [TestFixture, NonParallelizable]
    public class UT_BattlegroundGoalsOct7
    {
        [TestCase(14, null)] [TestCase(15, "Abermenai")] [TestCase(19, "Abermenai")]
        [TestCase(20, "Thidranki")] [TestCase(24, "Thidranki")] [TestCase(25, "Murdaigean")] [TestCase(29, "Murdaigean")]
        [TestCase(30, "Caledonia")] [TestCase(35, "Caledonia")] [TestCase(36, null)] [TestCase(50, null)]
        public void BracketsAreByLevelOnly(int level, string expected) =>
            Assert.That(BattlegroundBrackets.ForLevel(level)?.Name, Is.EqualTo(expected));

        [Test]
        public void DefaultsKeepBattlegroundsOff()
        {
            BotGoalSettings defaults = BotGoalSettings.Defaults;
            Assert.That(new[]
            {
                defaults.Levels1To14, defaults.Levels15To19, defaults.Levels20To24, defaults.Levels25To29,
                defaults.Levels30To35, defaults.Levels36To49, defaults.Level50,
            }.Select(row => row.Battlegrounds), Has.All.EqualTo(0));
        }

        [Test]
        public void OldSettingsFilesWithoutTheColumnStillLoad()
        {
            string directory = Path.Combine(Path.GetTempPath(), "bg-goal-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string path = Path.Combine(directory, BotGoalSettings.FileName);
                File.WriteAllText(path, "{\"Version\":1,\"Levels1To19\":{\"SoloPve\":90,\"GroupPve\":10,\"RvR\":0}," +
                    "\"Levels20To49\":{\"SoloPve\":60,\"GroupPve\":40,\"RvR\":0},\"Level50\":{\"SoloPve\":20,\"GroupPve\":60,\"RvR\":20}}");
                BotGoalSettings loaded = BotGoalSettings.Load(path);
                Assert.Multiple(() =>
                {
                    Assert.That(loaded.Levels20To24, Is.EqualTo(new BotGoalWeights(60, 40, 0, 0)));
                    Assert.That(loaded.Levels25To29, Is.EqualTo(new BotGoalWeights(60, 40, 0, 0)));
                    Assert.That(loaded.Levels30To35, Is.EqualTo(new BotGoalWeights(60, 40, 0, 0)));
                    Assert.That(loaded.Levels36To49, Is.EqualTo(new BotGoalWeights(60, 40, 0, 0)));
                });
            }
            finally { Directory.Delete(directory, true); }
        }

        [Test]
        public void VersionOneBattlegroundShareWithoutABracketKeepsItsPveOdds()
        {
            string directory = Path.Combine(Path.GetTempPath(), "bg-goal-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string path = Path.Combine(directory, BotGoalSettings.FileName);
                File.WriteAllText(path, "{\"Version\":1,\"Levels1To19\":{\"SoloPve\":60,\"GroupPve\":30,\"RvR\":0,\"Battlegrounds\":10}," +
                    "\"Levels20To49\":{\"SoloPve\":10,\"GroupPve\":60,\"RvR\":0,\"Battlegrounds\":30},\"Level50\":{\"SoloPve\":0,\"GroupPve\":0,\"RvR\":100}}");
                BotGoalSettings loaded = BotGoalSettings.Load(path);
                Assert.Multiple(() =>
                {
                    // 15-19 keeps the battleground share; the old 1-19 row renormalized 1-14 to 67/33.
                    Assert.That(loaded.Levels15To19, Is.EqualTo(new BotGoalWeights(60, 30, 0, 10)));
                    Assert.That(loaded.Levels1To14, Is.EqualTo(new BotGoalWeights(67, 33, 0, 0)));
                    // Levels 36-49 had no bracket: the old 10/70 and 60/70 become 14/86.
                    Assert.That(loaded.Levels36To49, Is.EqualTo(new BotGoalWeights(14, 86, 0, 0)));
                    Assert.That(loaded.Levels20To24, Is.EqualTo(new BotGoalWeights(10, 60, 0, 30)));
                });
            }
            finally { Directory.Delete(directory, true); }
        }

        [Test]
        public void EveryBattlegroundHasItsOwnPercentage()
        {
            string directory = Path.Combine(Path.GetTempPath(), "bg-goal-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string path = Path.Combine(directory, BotGoalSettings.FileName);
                (BotGoalSettings.Defaults with
                {
                    Levels20To24 = new(0, 0, 0, 100),
                    Levels25To29 = new(100, 0, 0, 0),
                    Levels30To35 = new(0, 100, 0, 0),
                }).Save(path, () => true);
                AutonomousBotGoalPolicy.Initialize(directory);
                Assert.Multiple(() =>
                {
                    for (int seed = 0; seed < 100; seed++)
                    {
                        Assert.That(AutonomousBotGoalPolicy.Choose(22, new Random(seed)), Is.EqualTo(eAutonomousObjectiveKind.Battleground));
                        Assert.That(AutonomousBotGoalPolicy.Choose(27, new Random(seed)), Is.EqualTo(eAutonomousObjectiveKind.SoloPve));
                        Assert.That(AutonomousBotGoalPolicy.Choose(32, new Random(seed)), Is.EqualTo(eAutonomousObjectiveKind.GroupPve));
                    }
                });
            }
            finally
            {
                Directory.Delete(directory, true);
                AutonomousBotGoalPolicy.Initialize(directory);
            }
        }

        [Test]
        public void LevelFiftyCannotHaveBattlegrounds() =>
            Assert.Throws<InvalidDataException>(() =>
                (BotGoalSettings.Defaults with { Level50 = new BotGoalWeights(20, 40, 30, 10) }).Validate());

        [Test]
        public void ChooseSplitsAllFourGoals()
        {
            var weights = new BotGoalWeights(40, 20, 10, 30);
            int[] choices = Enumerable.Range(0, 10000).Select(i => weights.Choose(i / 10000d)).ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(choices.Count(i => i == 0), Is.EqualTo(4000));
                Assert.That(choices.Count(i => i == 1), Is.EqualTo(2000));
                Assert.That(choices.Count(i => i == 2), Is.EqualTo(1000));
                Assert.That(choices.Count(i => i == 3), Is.EqualTo(3000));
            });
        }

        [Test]
        public void OutOfBracketBotsNeverRollBattlegrounds()
        {
            var weights = new BotGoalWeights(40, 20, 10, 30);
            Assert.That(Enumerable.Range(0, 1000).Select(i => weights.Choose(i / 1000d, excludeBattlegrounds: true)), Has.None.EqualTo(3));
            // A battleground-only row grinds solo while no bracket fits.
            Assert.That(new BotGoalWeights(0, 0, 0, 100).Choose(0.5, excludeBattlegrounds: true), Is.EqualTo(0));
        }

        [TestCase(10, 20, 30, 40, 100, 40)]
        [TestCase(10, 20, 30, 40, 25, 25)]
        [TestCase(10, 20, 30, 40, 0, 0)]
        public void UnusableBattlegroundSlotsReturnToPve(int solo, int group, int rvr, int battlegrounds, int eligible, int expected)
        {
            var target = new AutonomousObjectiveAssignments.Allocation(solo, group, rvr, battlegrounds);
            var limited = AutonomousObjectiveAssignments.LimitBattlegrounds(target, eligible);
            Assert.Multiple(() =>
            {
                Assert.That(limited.Battlegrounds, Is.EqualTo(expected));
                Assert.That(limited.RvR, Is.EqualTo(rvr));
                Assert.That(limited.SoloPve + limited.GroupPve + limited.RvR + limited.Battlegrounds, Is.EqualTo(solo + group + rvr + battlegrounds));
            });
        }
    }
}
