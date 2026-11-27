using System;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.PropertyCalc;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Pins the live crowd control immunity timers: 60 seconds for mez, casted stun, root and nearsight; five times the
/// duration for a melee style stun and a pet's stun.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class UT_CrowdControlImmunity
{
    private static readonly SpellLine TestLine = new("Test", "test", "test", true);
    private int _previousFlatLength;

    [SetUp]
    public void SetUp()
    {
        _previousFlatLength = Properties.IMMUNITY_TIMER_FLAT_LENGTH;
        Properties.IMMUNITY_TIMER_FLAT_LENGTH = 60;
    }

    [TearDown]
    public void TearDown()
    {
        Properties.IMMUNITY_TIMER_FLAT_LENGTH = _previousFlatLength;
    }

    [Test]
    public void FlatLengthDefaultIsSixtySeconds()
    {
        ServerPropertyAttribute attribute = typeof(Properties)
            .GetField(nameof(Properties.IMMUNITY_TIMER_FLAT_LENGTH))
            .GetCustomAttribute<ServerPropertyAttribute>();

        Assert.That(attribute.DefaultValue, Is.EqualTo(60));
    }

    [Test]
    public void MezGivesSixtySeconds()
    {
        GamePlayer caster = Actor<GamePlayer>();
        GamePlayer target = Actor<GamePlayer>();
        MesmerizeSpellHandler handler = new(caster, MakeSpell(eSpellType.Mesmerize, 30), TestLine);

        MezECSGameEffect effect = new(new(target, 30_000, 1.0, handler));

        Assert.That(effect.ImmunityDuration, Is.EqualTo(60_000));
    }

    [Test]
    public void CastedStunKeepsSixtySeconds()
    {
        GamePlayer caster = Actor<GamePlayer>();
        GamePlayer target = Actor<GamePlayer>();
        StunSpellHandler handler = new(caster, MakeSpell(eSpellType.Stun, 9), TestLine);

        StunECSGameEffect effect = new(new(target, 9_000, 1.0, handler));

        Assert.That(effect.ImmunityDuration, Is.EqualTo(60_000));
    }

    [TestCase(2, 10_000)]
    [TestCase(5, 25_000)]
    [TestCase(9, 45_000)]
    public void StyleStunGivesFiveTimesItsDuration(int durationSeconds, int expectedImmunity)
    {
        GamePlayer caster = Actor<GamePlayer>();
        GamePlayer target = Actor<GamePlayer>();
        StyleStun handler = new(caster, MakeSpell(eSpellType.StyleStun, durationSeconds), TestLine);

        StunECSGameEffect effect = new(new(target, durationSeconds * 1000, 1.0, handler));

        Assert.That(effect.ImmunityDuration, Is.EqualTo(expectedImmunity));
    }

    [TestCase(3, 15_000)]
    [TestCase(4, 20_000)]
    public void PetStunGivesFiveTimesItsDuration(int durationSeconds, int expectedImmunity)
    {
        GamePlayer owner = Actor<GamePlayer>();
        GameNPC pet = Actor<GameNPC>();
        Field(typeof(GameNPC), pet, "m_ownBrain", new ControlledMobBrain(owner) { Body = pet });
        GamePlayer target = Actor<GamePlayer>();
        StunSpellHandler handler = new(pet, MakeSpell(eSpellType.Stun, durationSeconds), TestLine);

        StunECSGameEffect effect = new(new(target, durationSeconds * 1000, 1.0, handler));

        Assert.That(effect.ImmunityDuration, Is.EqualTo(expectedImmunity));
    }

    [Test]
    public void BotStyleStunUsesThePlayerImmunityPath()
    {
        GamePlayer caster = Actor<GamePlayer>();
        GameBot bot = Actor<GameBot>();
        StyleStun handler = new(caster, MakeSpell(eSpellType.StyleStun, 9), TestLine);

        StunECSGameEffect effect = new(new(bot, 9_000, 1.0, handler));

        Assert.Multiple(() =>
        {
            Assert.That(effect.AppliedImmunityType, Is.EqualTo(ECSGameEffect.ImmunityType.Player));
            Assert.That(effect.ImmunityDuration, Is.EqualTo(45_000));
        });
    }

    [Test]
    public void RootGivesSixtySeconds()
    {
        GamePlayer caster = Actor<GamePlayer>();
        GamePlayer target = Actor<GamePlayer>();
        SpeedDecreaseSpellHandler handler = new(caster, MakeSpell(eSpellType.SpeedDecrease, 30, 99), TestLine);

        StatDebuffECSEffect effect = new(new(target, 30_000, 1.0, handler));

        Assert.Multiple(() =>
        {
            Assert.That(effect.TriggersImmunity, Is.True);
            Assert.That(effect.ImmunityDuration, Is.EqualTo(60_000));
        });
    }

    [Test]
    public void NearsightGivesSixtySeconds()
    {
        GamePlayer caster = Actor<GamePlayer>();
        GamePlayer target = Actor<GamePlayer>();
        NearsightSpellHandler handler = new(caster, MakeSpell(eSpellType.Nearsight, 30, 50), TestLine);

        NearsightECSGameEffect effect = new(new(target, 30_000, 1.0, handler));

        Assert.That(effect.ImmunityDuration, Is.EqualTo(60_000));
    }

    private static Spell MakeSpell(eSpellType type, int durationSeconds, double value = 0)
    {
        return new Spell(new DbSpell
        {
            SpellID = 900_000 + (int) type,
            Name = type.ToString(),
            Target = eSpellTarget.ENEMY.ToString(),
            Type = type.ToString(),
            Duration = durationSeconds,
            Value = value,
        }, 1);
    }

    private static T Actor<T>() where T : GameLiving
    {
        T actor = (T) RuntimeHelpers.GetUninitializedObject(typeof(T));
        Field(typeof(GameLiving), actor, "<BaseBuffBonusCategory>k__BackingField", new PropertyIndexer());
        Field(typeof(GameLiving), actor, "<SpecBuffBonusCategory>k__BackingField", new PropertyIndexer());
        Field(typeof(GameLiving), actor, "<ItemBonus>k__BackingField", new PropertyIndexer());
        Field(typeof(GameLiving), actor, "<AbilityBonus>k__BackingField", new PropertyIndexer());
        Field(typeof(GameLiving), actor, "<OtherBonus>k__BackingField", new PropertyIndexer());
        Field(typeof(GameLiving), actor, "<DebuffCategory>k__BackingField", new PropertyIndexer());
        Field(typeof(GameLiving), actor, "<SpecDebuffCategory>k__BackingField", new PropertyIndexer());
        Field(typeof(GameLiving), actor, "m_charStat", new short[8]);

        if (actor is GameNPC npc)
            Field(typeof(GameNPC), npc, "m_brains", new ArrayList());

        return actor;
    }

    private static void Field(Type type, object target, string name, object value) => type
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
        .SetValue(target, value);
}
