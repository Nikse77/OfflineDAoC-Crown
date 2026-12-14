using System.Collections.Generic;
using System.Linq;
using DOL.GS;
using DOL.GS.RealmAbilities;
using NUnit.Framework;
using static DOL.GS.AutonomousBotRealmAbilities;

namespace DOL.UnitTests
{
    /// <summary>Gamebots spend realm ability points like a player of their class.</summary>
    [TestFixture]
    public class UT_BotRealmAbilitiesOct6
    {
        private static readonly string[] Passives =
        {
            "AugStr", "AugCon", "AugDex", "AugQui", "AugAcuity", "Toughness", "AvoidanceOfMagic", "Determination", "Serenity",
            "MasteryOfPain", "MasteryOfParrying", "MasteryOfBlocking", "MasteryOfArms", "Dodger", "Regeneration", "Lifter",
            "MasteryOfMagery", "MasteryOfTheArcane", "WildPower", "EtherealBond", "MasteryOfHealing", "WildHealing",
            "MasteryOfArchery", "FalconsEye", "LongWind", "MasteryOfWater",
        };

        private static Dictionary<string, int> Catalog(params string[] keys) =>
            keys.Select(k => k.StartsWith("AtlasOF_") ? k : "AtlasOF_" + k).ToDictionary(k => k, k => k switch
            {
                Purge or PurgeReduced or SecondWind or IgnorePain or IgnorePainTank => 1,
                FirstAid => 3,
                _ => 5,
            });

        private static int Cost(string key, int level) => key switch
        {
            Purge or SecondWind => 10,
            PurgeReduced => 4,
            IgnorePain => 14,
            IgnorePainTank => 8,
            FirstAid => AtlasRAHelpers.GetCommonUpgradeCostFor3LevelsRA(level),
            _ => AtlasRAHelpers.GetCommonUpgradeCostFor5LevelsRA(level),
        };

        private static IEnumerable<TestCaseData> Classes()
        {
            string[] melee = Passives.Where(k => !k.Contains("Magery") && !k.Contains("Healing") && k != "MasteryOfArchery").ToArray();
            yield return new TestCaseData(Catalog(melee.Append(Purge).Append(SecondWind).Append(FirstAid).Append(IgnorePainTank).ToArray()),
                (int)eCharacterClass.Armsman, Archetype.Melee).SetName("Armsman-like");
            yield return new TestCaseData(Catalog("AugAcuity", "AugCon", "AugDex", "MasteryOfMagery", "WildPower", "Serenity",
                "Toughness", "EtherealBond", PurgeReduced, FirstAid, "MasteryOfTheArcane"), (int)eCharacterClass.Wizard, Archetype.Caster)
                .SetName("Wizard-like");
            yield return new TestCaseData(Catalog("AugAcuity", "AugCon", "AugDex", "MasteryOfHealing", "WildHealing", "Serenity",
                "Toughness", PurgeReduced, FirstAid), (int)eCharacterClass.Cleric, Archetype.Healer).SetName("Cleric-like");
            yield return new TestCaseData(Catalog("AugDex", "AugQui", "AugCon", "AugStr", "MasteryOfArchery", "FalconsEye", "Dodger",
                "Toughness", Purge, SecondWind), (int)eCharacterClass.Scout, Archetype.Archer).SetName("Scout-like");
        }

        [TestCaseSource(nameof(Classes))]
        public void TheBuildFitsTheClassGrowsWithPointsAndMeetsEveryPrerequisite(Dictionary<string, int> available, int classId, Archetype archetype)
        {
            Assert.That(ArchetypeOf(available.Keys, classId), Is.EqualTo(archetype));
            Dictionary<string, int> previous = new();
            for (int points = 0; points <= 120; points++)
            {
                var plan = Plan(available, archetype, classId, points, Cost);
                int spent = plan.Sum(pair => Enumerable.Range(0, pair.Value).Sum(level => Cost(pair.Key, level)));
                Assert.That(spent, Is.LessThanOrEqualTo(points), $"points={points}");
                foreach (var (key, level) in plan)
                {
                    Assert.That(available.ContainsKey(key), Is.True, key);
                    Assert.That(level, Is.LessThanOrEqualTo(available[key]), key);
                    if (Requirement(key, classId) is { } need)
                        Assert.That(plan.GetValueOrDefault(need.Key), Is.GreaterThanOrEqualTo(need.Level), $"{key} needs {need.Key} {need.Level} (points={points})");
                }
                foreach (var (key, level) in previous)
                    Assert.That(plan.GetValueOrDefault(key), Is.GreaterThanOrEqualTo(level), $"{key} never shrinks (points={points})");
                Assert.That(plan.ContainsKey(Purge) && plan.ContainsKey(PurgeReduced), Is.False, "one purge");
                previous = plan;
            }
            Assert.That(previous.Count, Is.GreaterThan(4), "a high rank buys a full build");
        }

        [Test]
        public void AMeleeBotBuysItsFirstMasteryOnlyAfterTheAugmentItNeeds()
        {
            var available = Catalog(Passives.Where(k => k.StartsWith("Aug") || k == "MasteryOfPain").ToArray());
            var plan = Plan(available, Archetype.Melee, (int)eCharacterClass.Armsman, 4, Cost);
            Assert.That(plan.Keys, Does.Not.Contain("AtlasOF_MasteryOfPain"), "4 points: the four stats at level 1, no mastery yet");
            Assert.That(Plan(available, Archetype.Melee, (int)eCharacterClass.Armsman, 40, Cost).Keys, Does.Not.Contain("AtlasOF_MasteryOfPain"),
                "40 points: the stats are at level 3, the mastery comes after them");
            plan = Plan(available, Archetype.Melee, (int)eCharacterClass.Armsman, 41, Cost);
            Assert.That(plan["AtlasOF_MasteryOfPain"], Is.EqualTo(1));
            Assert.That(plan["AtlasOF_AugDex"], Is.GreaterThanOrEqualTo(2), "its prerequisite");
        }

        // The real prices of Determination (1, 2, 3, 6, 10); everything else as in Cost.
        private static int RealCost(string key, int level) => key switch
        {
            "AtlasOF_Determination" or "AtlasOF_DeterminationHybrid" => new[] { 1, 2, 3, 6, 10 }[level],
            _ => Cost(key, level),
        };

        private static string[] Bought(Dictionary<string, int> available, int points) =>
            Plan(available, Archetype.Melee, (int)eCharacterClass.Armsman, points, RealCost)
                .Select(pair => pair.Key.Replace("AtlasOF_", "") + pair.Value).OrderBy(x => x).ToArray();

        [Test]
        public void TheMeleeBuildStartsWithTirelessDeterminationPurgeAndAvoidanceOfMagicInTheOwnersOrder()
        {
            var available = Catalog("Tireless", "Determination", PurgeReduced, "AvoidanceOfMagic", "AugCon", "AugDex");
            Assert.That(Bought(available, 1), Is.EqualTo(new[] { "Tireless1" }));
            Assert.That(Bought(available, 4), Is.EqualTo(new[] { "Determination2", "Tireless1" }), "1 + 3");
            Assert.That(Bought(available, 8), Is.EqualTo(new[] { "Determination2", "PurgeReduced1", "Tireless1" }), "+ 4");
            Assert.That(Bought(available, 12), Is.EqualTo(new[] { "AvoidanceOfMagic2", "Determination2", "PurgeReduced1", "Tireless1" }), "+ 1 + 3");
            Assert.That(Bought(available, 15), Is.EqualTo(new[] { "AvoidanceOfMagic2", "Determination3", "PurgeReduced1", "Tireless1" }), "+ 3");
            Assert.That(Bought(available, 21), Is.EqualTo(new[] { "AvoidanceOfMagic3", "Determination3", "PurgeReduced1", "Tireless1" }), "+ 6");
            Assert.That(Bought(available, 22), Does.Contain("AugCon1"), "then the stats");
        }

        [Test]
        public void AClassWithTheFullPurgeAndTheHybridDeterminationTakesThePurgeAfterAvoidanceOfMagicThree()
        {
            var available = Catalog("Tireless", "DeterminationHybrid", Purge, "AvoidanceOfMagic", "AugCon");
            available["AtlasOF_DeterminationHybrid"] = 3;
            Assert.That(Bought(available, 26), Is.EqualTo(new[] { "AvoidanceOfMagic3", "DeterminationHybrid3", "Tireless1" }),
                "1 + 3 + 4 + 3 + 6 = 17; the Purge costs 10 and the plan waits for it");
            Assert.That(Bought(available, 27), Is.EqualTo(new[] { "AvoidanceOfMagic3", "DeterminationHybrid3", "Purge1", "Tireless1" }));
        }

        [Test]
        public void TheStatsGoToLevelThreeAndOnlyThenTheMasteries()
        {
            var available = Catalog("AugCon", "AugDex", "AugStr", "AugQui", "MasteryOfPain");
            Assert.That(Bought(available, 40), Is.EqualTo(new[] { "AugCon3", "AugDex3", "AugQui3", "AugStr3" }), "4 stats x (1 + 3 + 6)");
            Assert.That(Bought(available, 41), Does.Contain("MasteryOfPain1"));
        }

        [Test]
        public void TheHealerBuildFollowsTheOwnersOrder()
        {
            var available = Catalog("AugAcuity", "Serenity", "MasteryOfHealing", Purge, "AugDex", "MasteryOfTheArt");
            string[] Healer(int points) => Plan(available, Archetype.Healer, (int)eCharacterClass.Cleric, points, Cost)
                .Select(pair => pair.Key.Replace("AtlasOF_", "") + pair.Value).OrderBy(x => x).ToArray();
            Assert.That(Healer(6), Is.EqualTo(new[] { "AugAcuity2", "MasteryOfHealing1", "Serenity1" }), "4 + 1 + 1");
            Assert.That(Healer(15), Is.EqualTo(new[] { "AugAcuity2", "MasteryOfHealing1", "Serenity1" }), "the Purge costs 10: the build waits for it");
            Assert.That(Healer(16), Is.EqualTo(new[] { "AugAcuity2", "MasteryOfHealing1", "Purge1", "Serenity1" }));
            Assert.That(Healer(29), Is.EqualTo(new[] { "AugAcuity3", "AugDex2", "MasteryOfHealing1", "Purge1", "Serenity2" }), "+ Serenity 2 (3), AugDex 2 (4), AugAcuity 3 (6)");
            Assert.That(Healer(39), Does.Contain("MasteryOfTheArt3"));
        }

        [Test]
        public void TheCasterBuildFollowsTheOwnersOrder()
        {
            var available = Catalog("AugAcuity", "Serenity", Purge, "MasteryOfTheArt", "WildPower", "AugDex", "MasteryOfMagery");
            string[] Caster(int points) => Plan(available, Archetype.Caster, (int)eCharacterClass.Wizard, points, Cost)
                .Select(pair => pair.Key.Replace("AtlasOF_", "") + pair.Value).OrderBy(x => x).ToArray();
            Assert.That(Caster(5), Is.EqualTo(new[] { "AugAcuity2", "Serenity1" }), "4 + 1");
            Assert.That(Caster(14), Is.EqualTo(new[] { "AugAcuity2", "Serenity1" }), "the Purge costs 10: the build waits for it");
            Assert.That(Caster(15), Is.EqualTo(new[] { "AugAcuity2", "Purge1", "Serenity1" }));
            Assert.That(Caster(24), Is.EqualTo(new[] { "AugAcuity3", "Purge1", "Serenity1", "Serenity2" }),
                "+ AugAcuity 3 (6), then Serenity 2 (3) before Mastery of the Art 2");
            Assert.That(Caster(27), Is.EqualTo(new[] { "AugAcuity3", "Purge1", "Serenity1", "Serenity2" }),
                "Mastery of the Art 2 costs 4: it waits");
            Assert.That(Caster(28), Is.EqualTo(new[] { "AugAcuity3", "MasteryOfTheArt2", "Purge1", "Serenity1", "Serenity2" }));
            Assert.That(Caster(40), Is.EqualTo(new[] { "AugAcuity3", "AugDex2", "MasteryOfMagery2", "MasteryOfTheArt2", "Purge1", "Serenity1", "Serenity2", "WildPower2" }),
                "+ Wild Power 2 (4), AugDex 2 (4), Mastery of Magery 2 (4)");
        }

        [Test]
        public void TheArcherBuildTakesTirelessAfterFalconsEyeAndAvoidanceOfMagicTwoAfterFalconsEyeTwo()
        {
            var available = Catalog("AugDex", "MasteryOfArchery", "FalconsEye", "Tireless", "AugQui", "Dodger", "AugCon", Purge, "AugStr",
                "Toughness", "AvoidanceOfMagic");
            string[] Archer(int points) => Plan(available, Archetype.Archer, (int)eCharacterClass.Scout, points, Cost)
                .Select(pair => pair.Key.Replace("AtlasOF_", "") + pair.Value).OrderBy(x => x).ToArray();
            Assert.That(Archer(13), Is.EqualTo(new[] { "AugDex3", "FalconsEye1", "MasteryOfArchery1", "Tireless1" }), "10 + 1 + 1 + 1");
            Assert.That(Archer(29), Is.EqualTo(new[] { "AugCon1", "AugDex3", "AugQui2", "Dodger1", "FalconsEye1", "MasteryOfArchery1", "Purge1", "Tireless1" }),
                "+ AugQui 2 (4), Dodger 1 (1), AugCon 1 (1), Purge (10)");
            Assert.That(Archer(60), Does.Contain("AvoidanceOfMagic2").And.Contain("FalconsEye2"));
        }

        [Test]
        public void SerenityNeedsAugAcuityTwoAndEtherealBondNeedsSerenityTwo()
        {
            Assert.That(Requirement("AtlasOF_Serenity", (int)eCharacterClass.Cleric), Is.EqualTo(("AtlasOF_AugAcuity", 2)));
            Assert.That(Requirement("AtlasOF_EtherealBond", (int)eCharacterClass.Cleric), Is.EqualTo(("AtlasOF_Serenity", 2)));
        }

        [TestCase((int)eCharacterClass.Friar, Archetype.Healer)]
        [TestCase((int)eCharacterClass.Warden, Archetype.Healer)]
        [TestCase((int)eCharacterClass.Bard, Archetype.Healer)]
        [TestCase((int)eCharacterClass.Armsman, Archetype.Melee)]
        public void TheMeleeClassesWithHealLinesPlayTheHealersBuild(int classId, Archetype expected) =>
            Assert.That(ArchetypeOf(Catalog("MasteryOfPain", "AugCon", "AugAcuity").Keys, classId), Is.EqualTo(expected));

        [TestCase(5, 0, ExpectedResult = 0)]
        [TestCase(20, 0, ExpectedResult = 1)]
        [TestCase(50, 23, ExpectedResult = 23)]
        public int PointsFollowThePlayerRule(int level, int realmLevel) => Points(level, realmLevel);

        [TestCase("trained-level|50|realm-points|17", ExpectedResult = 17)]
        [TestCase("trained-level|50", ExpectedResult = 0)]
        [TestCase("", ExpectedResult = 0)]
        [TestCase(null, ExpectedResult = 0)]
        public int TrainedRealmPointsAreReadFromTheSavedAbilities(string serialized) => GameBot.ParseTrainedRealmPoints(serialized);

        [Test]
        public void OnlyActivesBotsCanUseAreBought() =>
            Assert.That(UsableActives, Is.EquivalentTo(new[] { Purge, PurgeReduced, IgnorePainTank, IgnorePain, SecondWind, FirstAid }));
    }
}
