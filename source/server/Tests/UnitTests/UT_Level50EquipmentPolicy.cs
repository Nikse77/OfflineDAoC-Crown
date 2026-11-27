using System;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.PlayerClass;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Pins the level-50 equipment rules: the fourteen kit slots, the class/slot/level/quality identity of a kit piece,
/// the staff focus minimum and the weapon DPS minimum.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class UT_Level50EquipmentPolicy
{
    private sealed class TestInfiltrator : GameBot
    {
        private TestInfiltrator() : base((OfflineWorldBotRecord)null) { }
        public override ICharacterClass CharacterClass => new ClassInfiltrator();
        public override bool HasAbilityToUseItem(DbItemTemplate item) => true;
    }

    private sealed class TestServer : GameServer
    {
        protected override IObjectDatabase DataBaseImpl => EmptyDatabase;
    }

    private static readonly IObjectDatabase EmptyDatabase =
        DispatchProxy.Create<IObjectDatabase, UT_UnobservedConcentration.EmptyReads>();

    private GameServer _previousServer;

    [SetUp]
    public void SetUp()
    {
        _previousServer = GameServer.Instance;
        GameServer.LoadTestDouble((TestServer)RuntimeHelpers.GetUninitializedObject(typeof(TestServer)));
    }

    [TearDown]
    public void TearDown() => GameServer.LoadTestDouble(_previousServer);

    [Test]
    public void KitItemMustMatchClassAndSlot()
    {
        GameBot bot = Actor<TestInfiltrator>();
        DbInventoryItem item = Item("offline50_20260904_c9_s32_t41", 32);

        Assert.Multiple(() =>
        {
            Assert.That(Level50EquipmentPolicy.IsClassKitItem(bot, item, (eInventorySlot)32), Is.True);
            Assert.That(Level50EquipmentPolicy.IsClassKitItem(bot, item, (eInventorySlot)33), Is.False);
        });
    }

    [Test]
    public void KitItemOfAnotherClassIsNotAccepted()
    {
        GameBot bot = Actor<TestInfiltrator>();
        DbInventoryItem item = Item("offline50_20260904_c6_s32_t41", 32);

        Assert.That(Level50EquipmentPolicy.IsClassKitItem(bot, item, (eInventorySlot)32), Is.False);
    }

    [Test]
    public void StaffFocusMustReachFifty()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Level50EquipmentPolicy.HasFocus(FocusItem(50), 50), Is.True);
            Assert.That(Level50EquipmentPolicy.HasFocus(FocusItem(49), 50), Is.False);
        });
    }

    [Test]
    public void KitCoversOnlyTheFourteenEndgameSlots()
    {
        int[] pieces = [21, 22, 23, 24, 25, 26, 27, 28, 29, 32, 33, 34, 35, 36];

        Assert.Multiple(() =>
        {
            foreach (int slot in pieces)
                Assert.That(Level50EquipmentPolicy.IsKitSlot((eInventorySlot)slot), Is.True, $"slot {slot}");
            Assert.That(Level50EquipmentPolicy.IsKitSlot((eInventorySlot)30), Is.False);
            Assert.That(Level50EquipmentPolicy.IsKitSlot((eInventorySlot)37), Is.False);
        });
    }

    [Test]
    public void KitItemMustBeLevelFiftyAndQualityHundred()
    {
        GameBot bot = Actor<TestInfiltrator>();

        Assert.Multiple(() =>
        {
            Assert.That(Level50EquipmentPolicy.IsClassKitItem(bot,
                Item("offline50_20260904_c9_s32_t41", 32, level: 49), (eInventorySlot)32), Is.False);
            Assert.That(Level50EquipmentPolicy.IsClassKitItem(bot,
                Item("offline50_20260904_c9_s32_t41", 32, quality: 99), (eInventorySlot)32), Is.False);
            Assert.That(Level50EquipmentPolicy.IsClassKitItem(bot,
                Item("offline50_20260904_c9_s32_t41", 32), (eInventorySlot)32), Is.True);
        });
    }

    [Test]
    public void WeaponDpsIsAMinimum()
    {
        GameBot bot = Actor<TestInfiltrator>();
        Field(typeof(GameBot), bot, "<BotSpec>k__BackingField", new BotSpec
        {
            WeaponOneType = eObjectType.SlashingWeapon,
            SpecType = eSpecType.DualWield,
        });

        Assert.Multiple(() =>
        {
            Assert.That(Level50EquipmentPolicy.IsLegalWeapon(bot, Weapon(164), eInventorySlot.RightHandWeapon), Is.False);
            Assert.That(Level50EquipmentPolicy.IsLegalWeapon(bot, Weapon(165), eInventorySlot.RightHandWeapon), Is.True);
            Assert.That(Level50EquipmentPolicy.IsLegalWeapon(bot, Weapon(168), eInventorySlot.RightHandWeapon), Is.True);
        });
    }

    private static DbInventoryItem Item(string id, int itemType, int level = 50, int quality = 100)
    {
        return GameInventoryItem.Create(new DbItemTemplate
        {
            Id_nb = id,
            Name = "kit",
            Level = level,
            Quality = quality,
            Item_Type = itemType,
            Object_Type = (int)eObjectType.Magical,
        });
    }

    private static DbInventoryItem Weapon(int dps)
    {
        return GameInventoryItem.Create(new DbItemTemplate
        {
            Id_nb = $"weapon-{dps}",
            Name = "weapon",
            Level = 50,
            LevelRequirement = 0,
            Quality = 100,
            DPS_AF = dps,
            SPD_ABS = 30,
            Condition = 100_000,
            MaxCondition = 100_000,
            Durability = 100_000,
            MaxDurability = 100_000,
            Object_Type = (int)eObjectType.SlashingWeapon,
            Item_Type = Slot.RIGHTHAND,
            Hand = 0,
        });
    }

    private static DbInventoryItem FocusItem(int value)
    {
        return GameInventoryItem.Create(new DbItemUnique
        {
            Id_nb = "focus-test",
            Name = "focus staff",
            Level = 50,
            Quality = 100,
            Object_Type = (int)eObjectType.Staff,
            Item_Type = Slot.TWOHAND,
            ExtraBonusType = (int)eProperty.AllFocusLevels,
            ExtraBonus = value,
        });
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
