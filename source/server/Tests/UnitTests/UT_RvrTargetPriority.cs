using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.PlayerClass;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-10: the RvR target pick by the 2003 kill order (RvrTargetPriority).</summary>
    [TestFixture]
    public class UT_RvrTargetPriority
    {
        private static RvrTargetFacts Enemy(eCharacterClass characterClass, eRealm realm = eRealm.Albion, bool pet = false,
            bool fighting = false, int health = 100) => new(characterClass, realm, pet, fighting, health);

        [TestCase(eCharacterClass.Wizard, RvrKillRole.Caster)]
        [TestCase(eCharacterClass.Cleric, RvrKillRole.Healer)]
        [TestCase(eCharacterClass.Warden, RvrKillRole.Bladeturn)]
        [TestCase(eCharacterClass.Skald, RvrKillRole.CrowdControl)]
        [TestCase(eCharacterClass.Friar, RvrKillRole.Support)]
        [TestCase(eCharacterClass.Hunter, RvrKillRole.Archer)]
        [TestCase(eCharacterClass.Nightshade, RvrKillRole.Stealther)]
        [TestCase(eCharacterClass.Berserker, RvrKillRole.Melee)]
        [TestCase(eCharacterClass.Armsman, RvrKillRole.Tank)]
        [TestCase(eCharacterClass.Unknown, RvrKillRole.Unknown)]
        public void EachClassHasItsKillRole(eCharacterClass characterClass, RvrKillRole expected) =>
            Assert.That(RvrTargetPriority.KillRole(characterClass), Is.EqualTo(expected));

        [Test]
        public void CastersFirstTanksLast()
        {
            double[] order = new[] { RvrKillRole.Caster, RvrKillRole.Healer, RvrKillRole.Bladeturn, RvrKillRole.CrowdControl,
                RvrKillRole.Support, RvrKillRole.Archer, RvrKillRole.Stealther, RvrKillRole.Melee, RvrKillRole.Tank, RvrKillRole.Pet }
                .Select(RvrTargetPriority.BaseScore).ToArray();
            Assert.That(order, Is.Ordered.Descending);
        }

        [TestCase(eCharacterClass.Shaman, eRealm.Midgard, 130)]
        [TestCase(eCharacterClass.Healer, eRealm.Midgard, 85)]
        [TestCase(eCharacterClass.Bard, eRealm.Hibernia, 130)]
        [TestCase(eCharacterClass.Eldritch, eRealm.Hibernia, 120)]
        [TestCase(eCharacterClass.Druid, eRealm.Hibernia, 110)]
        [TestCase(eCharacterClass.Cleric, eRealm.Albion, 90)]   // Albion: the general order
        public void RealmVariants(eCharacterClass characterClass, eRealm realm, double expected) =>
            Assert.That(RvrTargetPriority.RealmScore(characterClass, realm), Is.EqualTo(expected));

        // Owner 2026-12-10 (review): whoever fights us scores at least 70, below the Warden, healers and casters.
        [TestCase(eCharacterClass.Armsman, 70)]     // tank 20
        [TestCase(eCharacterClass.Berserker, 70)]   // melee 40
        [TestCase(eCharacterClass.Hunter, 70)]      // archer 55
        [TestCase(eCharacterClass.Nightshade, 70)]  // stealther 50
        [TestCase(eCharacterClass.Friar, 70)]       // support 60
        [TestCase(eCharacterClass.Warden, 80)]
        [TestCase(eCharacterClass.Cleric, 90)]
        [TestCase(eCharacterClass.Wizard, 100)]
        public void WhoeverFightsUsScoresAtLeastSeventy(eCharacterClass characterClass, double expected) =>
            Assert.That(RvrTargetPriority.Score(Enemy(characterClass, fighting: true)), Is.EqualTo(expected));

        [Test]
        public void WoundsAddAfterTheFloorAndPetsGetNoFloor()
        {
            Assert.That(RvrTargetPriority.Score(Enemy(eCharacterClass.Wizard)), Is.EqualTo(100));
            Assert.That(RvrTargetPriority.Score(Enemy(eCharacterClass.Wizard, health: 0)), Is.EqualTo(115).Within(1e-9));
            Assert.That(RvrTargetPriority.Score(Enemy(eCharacterClass.Armsman, fighting: true, health: 0)), Is.EqualTo(85).Within(1e-9));
            Assert.That(RvrTargetPriority.Score(Enemy(eCharacterClass.Wizard, pet: true, fighting: true)), Is.EqualTo(5));
        }

        [Test]
        public void TheSwitchIsOnByDefault()
        {
            var field = typeof(RvrTargetPriority).GetField(nameof(RvrTargetPriority.RVR_TARGET_PRIORITY_ENABLED));
            var attribute = (DOL.GS.ServerProperties.ServerPropertyAttribute)field.GetCustomAttributes(
                typeof(DOL.GS.ServerProperties.ServerPropertyAttribute), false)[0];
            Assert.That(attribute.DefaultValue, Is.EqualTo(true));
        }

        [Test]
        public void TheJitterIsFixedForAPairAndWithinTwentyPercent()
        {
            for (long bot = 1; bot < 200; bot++)
                for (long target = 1; target < 20; target++)
                {
                    double jitter = RvrTargetPriority.Jitter(bot, target);
                    Assert.That(jitter, Is.InRange(0.8, 1.2));
                    Assert.That(RvrTargetPriority.Jitter(bot, target), Is.EqualTo(jitter));
                }
        }

        [Test]
        public void MostBotsPickTheHealerOverTwoTanks()
        {
            var facts = new[] { Enemy(eCharacterClass.Armsman), Enemy(eCharacterClass.Cleric), Enemy(eCharacterClass.Paladin) };
            long[] keys = { 11, 12, 13 };
            int healer = Enumerable.Range(1, 100).Count(bot => RvrTargetPriority.Pick(bot, facts, keys) == 1);
            Assert.That(healer, Is.EqualTo(100)); // 90 × 0.8 still beats 20 × 1.2
        }

        [Test]
        public void CloseScoresSplitTheGroup()
        {
            // A Cleric (90) and a Wizard (100) are within the wobble of each other: some bots take each.
            var facts = new[] { Enemy(eCharacterClass.Cleric), Enemy(eCharacterClass.Wizard) };
            long[] keys = { 21, 22 };
            int cleric = Enumerable.Range(1, 200).Count(bot => RvrTargetPriority.Pick(bot, facts, keys) == 0);
            Assert.That(cleric, Is.InRange(1, 199));
        }

        [Test]
        public void NoCandidateNoPick()
        {
            Assert.That(RvrTargetPriority.Pick(1, new RvrTargetFacts[0], new long[0]), Is.EqualTo(-1));
            Assert.That(RvrTargetPriority.Pick(1, new[] { Enemy(eCharacterClass.Wizard) }, new long[0]), Is.EqualTo(-1));
        }

        [TestCase(true, true, true, true)]
        [TestCase(false, true, true, false)]
        [TestCase(true, false, true, false)]
        [TestCase(true, true, false, false)]
        public void CompanionKillOrderNeedsTheSwitchAPlayerLeaderAndRvR(bool enabled, bool playerLed, bool rvr, bool expected) =>
            Assert.That(RvrTargetPriority.CompanionUsesKillOrder(enabled, playerLed, rvr), Is.EqualTo(expected));

        [TestCase(eRealm.Albion, eRealm.Midgard, true)]
        [TestCase(eRealm.Albion, eRealm.Hibernia, true)]
        [TestCase(eRealm.Albion, eRealm.Albion, false)]
        [TestCase(eRealm.Albion, eRealm.None, false)]
        public void CompanionTargetsOnlyAnotherPlayerRealm(eRealm actor, eRealm target, bool expected) =>
            Assert.That(RvrTargetPriority.IsEnemyRealmTarget(actor, target), Is.EqualTo(expected));

        [Test]
        public void FactsOfGameBotIsNotAPetAndKeepsItsClass()
        {
            var bot = NewNpc<TestGameBot>();
            SetClass(bot, new ClassWizard());

            var facts = RvrTargetPriority.FactsOf(bot, bot);
            Assert.Multiple(() =>
            {
                Assert.That(facts.IsPet, Is.False);
                Assert.That(facts.Class, Is.EqualTo(eCharacterClass.Wizard));
            });
        }

        [Test]
        public void FactsOfNecromancerServantUsesItsOwnersClass()
        {
            var owner = NewNpc<GameBot>();
            SetClass(owner, new ClassNecromancer());
            var servant = NewNpc<TestNecromancerPet>();
            typeof(GameNPC).GetField("m_ownBrain", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(servant, new NecromancerPetBrain(owner));

            var facts = RvrTargetPriority.FactsOf(owner, servant);
            Assert.Multiple(() =>
            {
                Assert.That(facts.IsPet, Is.False);
                Assert.That(facts.Class, Is.EqualTo(eCharacterClass.Necromancer));
            });
        }

        private sealed class TestGameBot : GameBot
        {
            public TestGameBot() : base((OfflineWorldBotRecord)null) { }
            public override byte HealthPercent => 100;
        }

        private sealed class TestNecromancerPet : NecromancerPet
        {
            public TestNecromancerPet() : base((INpcTemplate)null) { }
            public override byte HealthPercent => 100;
        }

        private static T NewNpc<T>() where T : GameNPC
        {
            var npc = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            typeof(GameNPC).GetField("m_brains", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(npc, new ArrayList());
            return npc;
        }

        private static void SetClass(GameBot bot, ICharacterClass characterClass) =>
            typeof(GameBot).GetField("m_characterClass", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(bot, characterClass);
    }
}
