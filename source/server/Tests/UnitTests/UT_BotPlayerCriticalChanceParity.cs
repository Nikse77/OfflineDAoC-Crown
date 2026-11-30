using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.PlayerClass;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots share the +10 base critical chance.</summary>
    [TestFixture]
    public class UT_BotPlayerCriticalChanceParity
    {
        private readonly List<GameLiving> _actors = new();

        [TearDown]
        public void TearDown()
        {
            foreach (GameLiving actor in _actors)
            {
                if (actor.effectListComponent != null)
                    ServiceObjectStore.Remove(actor.effectListComponent);
            }

            _actors.Clear();
        }

        [Test]
        public void PlayerAndBotGetTheMeleeBaseCritWhileNpcDoesNot()
        {
            TestPlayer player = Actor<TestPlayer>();
            TestBot bot = Actor<TestBot>();
            TestNpc npc = Actor<TestNpc>();

            foreach (GameLiving actor in new GameLiving[] { player, bot, npc })
                actor.AbilityBonus[eProperty.CriticalMeleeHitChance] = 5;

            CriticalMeleeHitChanceCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValue(player, eProperty.CriticalMeleeHitChance), Is.EqualTo(15));
                Assert.That(calculator.CalcValue(bot, eProperty.CriticalMeleeHitChance), Is.EqualTo(15));
                Assert.That(calculator.CalcValue(npc, eProperty.CriticalMeleeHitChance), Is.EqualTo(5));
            });
        }

        [Test]
        public void PlayerAndBotGetTheArcheryBaseCritWhileNpcDoesNot()
        {
            TestPlayer player = Actor<TestPlayer>();
            TestBot bot = Actor<TestBot>();
            TestNpc npc = Actor<TestNpc>();

            foreach (GameLiving actor in new GameLiving[] { player, bot, npc })
                actor.AbilityBonus[eProperty.CriticalArcheryHitChance] = 5;

            CriticalArcheryHitChanceCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValue(player, eProperty.CriticalArcheryHitChance), Is.EqualTo(15));
                Assert.That(calculator.CalcValue(bot, eProperty.CriticalArcheryHitChance), Is.EqualTo(15));
                Assert.That(calculator.CalcValue(npc, eProperty.CriticalArcheryHitChance), Is.EqualTo(5));
            });
        }

        [Test]
        public void PlayerAndBotListCastersGetTheSpellBaseCritWhileNpcDoesNot()
        {
            TestPlayer player = Actor<TestPlayer>();
            TestBot bot = Actor<TestBot>();
            TestNpc npc = Actor<TestNpc>();

            foreach (GameLiving actor in new GameLiving[] { player, bot, npc })
                actor.AbilityBonus[eProperty.CriticalSpellHitChance] = 5;

            CriticalSpellHitChanceCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValue(player, eProperty.CriticalSpellHitChance), Is.EqualTo(15));
                Assert.That(calculator.CalcValue(bot, eProperty.CriticalSpellHitChance), Is.EqualTo(15));
                Assert.That(calculator.CalcValue(npc, eProperty.CriticalSpellHitChance), Is.EqualTo(5));
            });
        }

        private sealed class TestPlayer : GamePlayer
        {
            private TestPlayer() : base(null, null) { }
            public override byte Level { get; set; }
            public override ICharacterClass CharacterClass => new ClassWizard();
        }

        private sealed class TestBot : GameBot
        {
            private TestBot() : base((OfflineWorldBotRecord)null) { }
            public override byte Level { get; set; }
            public override ICharacterClass CharacterClass => new ClassWizard();
        }

        private sealed class TestNpc : GameNPC
        {
            private TestNpc() { }
            public override byte Level { get; set; }
        }

        private T Actor<T>() where T : GameLiving
        {
            T actor = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            actor.ObjectState = GameObject.eObjectState.Active;
            Field(typeof(GameLiving), actor, "<BaseBuffBonusCategory>k__BackingField", new PropertyIndexer());
            Field(typeof(GameLiving), actor, "<SpecBuffBonusCategory>k__BackingField", new PropertyIndexer());
            Field(typeof(GameLiving), actor, "<ItemBonus>k__BackingField", new PropertyIndexer());
            Field(typeof(GameLiving), actor, "<AbilityBonus>k__BackingField", new PropertyIndexer());
            Field(typeof(GameLiving), actor, "<OtherBonus>k__BackingField", new PropertyIndexer());
            Field(typeof(GameLiving), actor, "<DebuffCategory>k__BackingField", new PropertyIndexer());
            Field(typeof(GameLiving), actor, "<SpecDebuffCategory>k__BackingField", new PropertyIndexer());
            if (actor is GameNPC)
                Field(typeof(GameNPC), actor, "m_brains", new ArrayList());
            actor.Level = 50;
            actor.effectListComponent = EffectListComponent.Create(actor);
            _actors.Add(actor);
            return actor;
        }

        private static void Field(Type type, object target, string name, object value) =>
            type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    }
}
