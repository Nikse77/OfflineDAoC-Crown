using System;
using System.IO;
using System.Linq;
using DOL.GS;
using NUnit.Framework;
using OfflineDaoc.Configuration;

namespace DOL.UnitTests
{
    /// <summary>
    /// Battlegrounds as the fourth bot goal (owner, 2026-10-07): brackets by level only, a fixed count
    /// per realm and band, never for level 50, and slots only for levels with a bracket. Cathal Valley
    /// adds the 36-49 bracket.
    /// </summary>
    [TestFixture, NonParallelizable]
    public class UT_BattlegroundGoalsOct7
    {
        [TestCase(14, null)] [TestCase(15, "Abermenai")] [TestCase(19, "Abermenai")]
        [TestCase(20, "Thidranki")] [TestCase(24, "Thidranki")] [TestCase(25, "Murdaigean")] [TestCase(29, "Murdaigean")]
        [TestCase(30, "Caledonia")] [TestCase(35, "Caledonia")] [TestCase(36, "Cathal Valley")]
        [TestCase(44, "Cathal Valley")] [TestCase(45, "Cathal Valley")] [TestCase(49, "Cathal Valley")]
        [TestCase(50, null)]
        public void BracketsAreByLevelOnly(int level, string expected) =>
            Assert.That(BattlegroundBrackets.ForLevel(level)?.Name, Is.EqualTo(expected));

        [Test]
        public void CathalValleyHasItsOwnArrivalAndFieldPoints()
        {
            BattlegroundBrackets.Bracket cathal = BattlegroundBrackets.ForLevel(36);
            Assert.That(cathal, Is.Not.Null);
            Assert.That(BattlegroundBrackets.Count, Is.EqualTo(5));
            Assert.That(cathal.RegionId, Is.EqualTo(165));
            Assert.That(cathal.MinLevel, Is.EqualTo(36));
            Assert.That(cathal.MaxLevel, Is.EqualTo(49));
            Assert.That(cathal.CentralKeep, Is.EqualTo("Dun Orseo"));
            GameLocation entry = BattlegroundBrackets.Entry(cathal, eRealm.Albion);
            GameLocation field = BattlegroundBrackets.BotArrival(cathal, eRealm.Albion);
            Assert.Multiple(() =>
            {
                Assert.That(entry.RegionID, Is.EqualTo(165));
                Assert.That(entry.X, Is.EqualTo(583575));
                Assert.That(entry.Y, Is.EqualTo(584548));
                Assert.That(field.RegionID, Is.EqualTo(165));
                Assert.That(field.X, Is.EqualTo(582900));
                Assert.That(field.Y, Is.EqualTo(583550));
                Assert.That(field.Z, Is.EqualTo(4897));
            });
        }

        [Test]
        public void CathalValleyUsesTheClassicBorderKeepExitDestinations()
        {
            BattlegroundBrackets.Bracket cathal = BattlegroundBrackets.ForLevel(45);
            Assert.That(cathal, Is.Not.Null);
            GameLocation albion = BattlegroundBrackets.ExitDestination(cathal, eRealm.Albion);
            GameLocation midgard = BattlegroundBrackets.ExitDestination(cathal, eRealm.Midgard);
            GameLocation hibernia = BattlegroundBrackets.ExitDestination(cathal, eRealm.Hibernia);
            Assert.Multiple(() =>
            {
                Assert.That(albion.RegionID, Is.EqualTo(1));
                Assert.That(albion.X, Is.EqualTo(585039));
                Assert.That(albion.Y, Is.EqualTo(477305));
                Assert.That(albion.Z, Is.EqualTo(2600));
                Assert.That(midgard.RegionID, Is.EqualTo(100));
                Assert.That(midgard.X, Is.EqualTo(766160));
                Assert.That(midgard.Y, Is.EqualTo(669487));
                Assert.That(midgard.Z, Is.EqualTo(5736));
                Assert.That(hibernia.RegionID, Is.EqualTo(200));
                Assert.That(hibernia.X, Is.EqualTo(334435));
                Assert.That(hibernia.Y, Is.EqualTo(419941));
                Assert.That(hibernia.Z, Is.EqualTo(5184));
                Assert.That(BattlegroundBrackets.ExitDestination(cathal, eRealm.None), Is.Null);
                Assert.That(BattlegroundBrackets.ExitDestination(BattlegroundBrackets.ForLevel(30), eRealm.Albion), Is.Null);
            });
        }

        [Test]
        public void DefaultsSetTheFixedBattlegroundCount()
        {
            BotGoalSettings defaults = BotGoalSettings.Defaults;
            Assert.Multiple(() =>
            {
                Assert.That(defaults.Levels1To14.Battlegrounds, Is.EqualTo(0));
                Assert.That(defaults.Levels15To19.Battlegrounds, Is.EqualTo(32));
                Assert.That(defaults.Levels20To24.Battlegrounds, Is.EqualTo(32));
                Assert.That(defaults.Levels25To29.Battlegrounds, Is.EqualTo(32));
                Assert.That(defaults.Levels30To35.Battlegrounds, Is.EqualTo(32));
                Assert.That(defaults.Levels36To49.Battlegrounds, Is.EqualTo(8));
                Assert.That(defaults.Level50.Battlegrounds, Is.EqualTo(0));
                Assert.That(defaults.Levels15To19.SoloPve, Is.EqualTo(10));
                Assert.That(defaults.Levels15To19.GroupPve, Is.EqualTo(90));
            });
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
                    Assert.That(loaded.Levels15To19, Is.EqualTo(new BotGoalWeights(10, 90, 0, 32)));
                    Assert.That(loaded.Levels20To24, Is.EqualTo(new BotGoalWeights(10, 90, 0, 32)));
                    Assert.That(loaded.Levels25To29, Is.EqualTo(new BotGoalWeights(10, 90, 0, 32)));
                    Assert.That(loaded.Levels30To35, Is.EqualTo(new BotGoalWeights(10, 90, 0, 32)));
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
                    // The 15-35 bands take the v3 fixed 32 / 10 / 90; the old PvE odds of 1-14 and
                    // 36-49 are preserved normalized because the legacy rows have no BG count.
                    Assert.That(loaded.Levels15To19, Is.EqualTo(new BotGoalWeights(10, 90, 0, 32)));
                    Assert.That(loaded.Levels1To14, Is.EqualTo(new BotGoalWeights(67, 33, 0, 0)));
                    Assert.That(loaded.Levels36To49, Is.EqualTo(new BotGoalWeights(14, 86, 0, 0)));
                    Assert.That(loaded.Levels20To24, Is.EqualTo(new BotGoalWeights(10, 90, 0, 32)));
                });
            }
            finally { Directory.Delete(directory, true); }
        }

        [Test]
        public void EveryBattlegroundHasItsOwnFixedCount()
        {
            string directory = Path.Combine(Path.GetTempPath(), "bg-goal-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string path = Path.Combine(directory, BotGoalSettings.FileName);
                (BotGoalSettings.Defaults with
                {
                    Levels20To24 = new(10, 90, 0, 32),
                    Levels25To29 = new(10, 90, 0, 12),
                    Levels30To35 = new(10, 90, 0, 40),
                    Levels36To49 = new(10, 90, 0, 8),
                }).Save(path, () => true);
                AutonomousBotGoalPolicy.Initialize(directory);
                Assert.Multiple(() =>
                {
                    Assert.That(AutonomousObjectiveAssignments.TargetForPopulation(100, 20).Battlegrounds, Is.EqualTo(32));
                    Assert.That(AutonomousObjectiveAssignments.TargetForPopulation(100, 25).Battlegrounds, Is.EqualTo(12));
                    Assert.That(AutonomousObjectiveAssignments.TargetForPopulation(100, 30).Battlegrounds, Is.EqualTo(40));
                    Assert.That(AutonomousObjectiveAssignments.TargetForPopulation(100, 36).Battlegrounds, Is.EqualTo(8));
                    Assert.That(AutonomousObjectiveAssignments.TargetForPopulation(20, 30).Battlegrounds, Is.EqualTo(20));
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
                (BotGoalSettings.Defaults with { Level50 = new BotGoalWeights(20, 40, 40, 10) }).Validate());

        [Test]
        public void ChooseSplitsTheThreePercentageGoals()
        {
            var weights = new BotGoalWeights(40, 20, 40, 32);
            int[] choices = Enumerable.Range(0, 10000).Select(i => weights.Choose(i / 10000d)).ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(choices.Count(i => i == 0), Is.EqualTo(4000));
                Assert.That(choices.Count(i => i == 1), Is.EqualTo(2000));
                Assert.That(choices.Count(i => i == 2), Is.EqualTo(4000));
                Assert.That(choices, Has.None.EqualTo(3));
            });
        }

        [Test]
        public void ChooseNeverRollsBattlegrounds()
        {
            var weights = new BotGoalWeights(40, 20, 40, 32);
            Assert.That(Enumerable.Range(0, 1000).Select(i => weights.Choose(i / 1000d, excludeBattlegrounds: true)), Has.None.EqualTo(3));
            // The battleground count is a target, not a random goal; a row with no percentage goals falls back to group PvE.
            Assert.That(new BotGoalWeights(0, 0, 0, 100).Choose(0.5, excludeBattlegrounds: true), Is.EqualTo(1));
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

        [TestCase(32, 0, 8)]
        [TestCase(32, 24, 8)]
        [TestCase(32, 25, 7)]
        [TestCase(32, 32, 0)]
        [TestCase(19, 18, 1)]
        [TestCase(10, 20, 0)]
        public void BattlegroundFillRoomIsRamped(int target, int current, int expected) =>
            Assert.That(AutonomousObjectiveAssignments.BattlegroundFillRoom(target, current), Is.EqualTo(expected));

        [TestCase(31, 32, true)]
        [TestCase(32, 32, false)]
        [TestCase(0, 0, false)]
        [TestCase(20, 19, false)]
        public void BattlegroundReentryStopsAtTheCap(int current, int target, bool expected) =>
            Assert.That(AutonomousObjectiveAssignments.ShouldReenterBattleground(current, target), Is.EqualTo(expected));

        [TestCase(15, false)]
        [TestCase(35, false)]
        [TestCase(36, true)]
        [TestCase(49, true)]
        [TestCase(50, true)]
        public void TownDowntimeIsForLevelThirtySixAndAbove(int level, bool expected) =>
            Assert.That(AutonomousObjectiveAssignments.TownDowntimeAllowed(level), Is.EqualTo(expected));
    }
}
