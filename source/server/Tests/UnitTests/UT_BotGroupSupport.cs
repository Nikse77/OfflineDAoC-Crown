using System.Linq;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    public class UT_BotGroupSupport
    {
        private sealed class TestPlayer : GamePlayer
        {
            private TestPlayer() : base(null, null) { }
            public byte TestHealth { get; set; } = 100;
            public override byte HealthPercent => TestHealth;
        }

        private sealed class TestBot : GameBot
        {
            private TestBot() : base((OfflineWorldBotRecord)null) { }
            public byte TestHealth { get; set; } = 100;
            public override byte HealthPercent => TestHealth;
        }

        [TestCase(0, 0, 0)]
        [TestCase(1, 0, 0)]
        [TestCase(2, 0, 1)]
        [TestCase(6, 0, 3)]
        [TestCase(6, 5, 1)]
        [TestCase(2, 2, 0)]
        public void CombatKeepsHealingCapacity(int healers, int critical, int expected) =>
            Assert.That(BotGroupSupport.CombatResurrectionBudget(healers, critical), Is.EqualTo(expected));

        [Test]
        public void IncomingHealingDistributesTargetsWithoutPreventingNeededSecondHeal()
        {
            Assert.That(BotGroupSupport.ProjectedHealthPercent(200, 1000, 400), Is.EqualTo(60));
            Assert.That(BotGroupSupport.ProjectedHealthPercent(400, 1000, 0), Is.LessThan(60));
            Assert.That(BotGroupSupport.ProjectedHealthPercent(100, 1000, 200), Is.LessThan(40));
            Assert.That(BotGroupSupport.ProjectedHealthPercent(600, 1000, 400), Is.EqualTo(100));
        }

        [TestCase(79, false, true)]
        [TestCase(80, false, false)]
        [TestCase(96, false, false)]
        [TestCase(96, true, true)]
        [TestCase(99, true, false)]
        public void HealReservationKeepsTopUpTargetsAboveCombatThreshold(int healthPercent, bool topUp, bool expected) =>
            Assert.That(BotGroupSupport.IsHealReservationCandidate(healthPercent, topUp), Is.EqualTo(expected));

        [Test]
        public void TopUpReservationUsesTheHealerStationThreshold()
        {
            Assert.That(BotGroupSupport.HealReservationBelowPercent(topUp: true),
                Is.EqualTo(BotHealerStation.TopUpBelowPercent));
            Assert.That(BotGroupSupport.HealReservationBelowPercent(topUp: false),
                Is.EqualTo(BotGroupSupport.CombatHealBelowPercent));
        }

        [Test]
        public void OrdinaryTwoHealerCombatPartyReservesOnlyOneResurrector()
        {
            var reservations = new CompanionRaidResurrectionReservations<object>();
            int budget = BotGroupSupport.CombatResurrectionBudget(2, 0);
            object caster = new(), corpse = new();
            Assert.That(reservations.TryReserve(caster, corpse, 0, 4000, true, true, budget + 1, false), Is.True);
            Assert.That(reservations.TryReserve(new(), corpse, 0, 4000, true, true, budget + 1, false), Is.False);
            Assert.That(reservations.TryReserve(new(), new(), 0, 4000, true, true, budget + 1, false), Is.False);
            reservations.ReleaseCaster(caster);
            Assert.That(reservations.TryReserve(new(), corpse, 0, 4000, true, true, budget + 1, false), Is.True);
        }

        [Test]
        public void PlayerLedHealerPrefersAnyPlayerThenTheWorsePlayer()
        {
            TestPlayer first = Actor<TestPlayer>();
            TestPlayer second = Actor<TestPlayer>();
            TestBot bot = Actor<TestBot>();
            TestBot otherBot = Actor<TestBot>();
            first.TestHealth = 80;
            second.TestHealth = 20;
            bot.TestHealth = 10;
            otherBot.TestHealth = 50;

            Assert.Multiple(() =>
            {
                Assert.That(BotGroupSupport.PreferPlayerFirst(second, first), Is.True,
                    "between two players the worse one wins");
                Assert.That(BotGroupSupport.PreferPlayerFirst(first, second), Is.False);
                Assert.That(BotGroupSupport.PreferPlayerFirst(first, bot), Is.True,
                    "a player is healed before a more wounded non-player");
                Assert.That(BotGroupSupport.PreferPlayerFirst(bot, first), Is.False);
                Assert.That(BotGroupSupport.PreferPlayerFirst(bot, otherBot), Is.True,
                    "between non-players the worse one still wins");
                Assert.That(BotGroupSupport.PreferPlayerFirst(null, first), Is.False);
                Assert.That(BotGroupSupport.PreferPlayerFirst(first, null), Is.True);
            });
        }

        [Test]
        public void PlayerFirstByHealthOrdersPlayersBeforeBotsAndWorstFirst()
        {
            TestPlayer full = Actor<TestPlayer>();
            TestPlayer hurt = Actor<TestPlayer>();
            TestBot companion = Actor<TestBot>();
            TestBot woundedCompanion = Actor<TestBot>();
            full.TestHealth = 90;
            hurt.TestHealth = 20;
            companion.TestHealth = 10;
            woundedCompanion.TestHealth = 5;

            GameLiving[] ordered = BotGroupSupport
                .PlayerFirstByHealth(new GameLiving[] { companion, full, woundedCompanion, hurt })
                .ToArray();

            Assert.That(ordered, Is.EqualTo(new GameLiving[] { hurt, full, woundedCompanion, companion }),
                "players first by health, then non-players by health");
        }

        private static T Actor<T>() where T : GameLiving =>
            (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    }
}
