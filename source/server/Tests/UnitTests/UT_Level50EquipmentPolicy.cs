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
/// Pins the pure level-50 equipment rules: the class kit is recognised by class and slot, and a staff carries
/// focus only when its focus line reaches the level-50 requirement.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class UT_Level50EquipmentPolicy
{
    private sealed class TestInfiltrator : GameBot
    {
        private TestInfiltrator() : base((OfflineWorldBotRecord)null) { }
        public override ICharacterClass CharacterClass => new ClassInfiltrator();
    }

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

    private static DbInventoryItem Item(string id, int itemType)
    {
        return GameInventoryItem.Create(new DbItemTemplate
        {
            Id_nb = id,
            Name = "kit",
            Level = 50,
            Quality = 100,
            Item_Type = itemType,
            Object_Type = (int)eObjectType.Magical,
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
