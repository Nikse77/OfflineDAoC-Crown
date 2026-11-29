using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// The 0xE9 family table of the patched SKILLS window. The cases are the real Theurgist
/// Earth line from the world database: one armor-factor family, one armor-absorption family
/// and one damage-add family (Power, Burst and Fury are ranks of the same spell).
/// </summary>
[TestFixture]
public class UT_SpellFamilies
{
    private static Spell Spell(int id, string name, eSpellType type, eSpellTarget target,
        int group, int effect, int damageType = 0, int radius = 0) =>
        new(new DbSpell
        {
            SpellID = id,
            TooltipId = (ushort)id,
            Name = name,
            Type = type.ToString(),
            Target = target.ToString(),
            SpellGroup = group,
            EffectGroup = effect,
            DamageType = damageType,
            Radius = radius,
            Duration = 1200,
        }, 1);

    [Test]
    public void TheurgistEarthFamiliesMatchTheSkillsWindow()
    {
        var earth = new SpellLine("Path of Earth", "Path of Earth", 86, "Earth Magic", false);
        var pairs = new List<(SpellLine, Spell)>
        {
            (earth, Spell(1001, "Amethyst Shield", eSpellType.BaseArmorFactorBuff, eSpellTarget.SELF, 1, 1)),
            (earth, Spell(1002, "Amethyst Shield (Enhanced)", eSpellType.BaseArmorFactorBuff, eSpellTarget.SELF, 1, 1)),
            (earth, Spell(1003, "Ruby Shield", eSpellType.BaseArmorFactorBuff, eSpellTarget.SELF, 1, 1)),
            (earth, Spell(1004, "Diamond Shield", eSpellType.SpecArmorFactorBuff, eSpellTarget.SELF, 1, 1)),
            (earth, Spell(1011, "Minor Earthen Power", eSpellType.DamageAdd, eSpellTarget.REALM, 11, 40, 14)),
            (earth, Spell(1012, "Earthen Power", eSpellType.DamageAdd, eSpellTarget.REALM, 11, 40, 14)),
            (earth, Spell(1013, "Greater Earthen Power", eSpellType.DamageAdd, eSpellTarget.REALM, 11, 40, 14)),
            (earth, Spell(1021, "Minor Earthen Burst", eSpellType.DamageAdd, eSpellTarget.REALM, 11, 40, 14)),
            (earth, Spell(1022, "Great Earthen Burst", eSpellType.DamageAdd, eSpellTarget.REALM, 11, 40, 14)),
            (earth, Spell(1031, "Earthen Fury", eSpellType.DamageAdd, eSpellTarget.REALM, 11, 40, 14)),
            (earth, Spell(1032, "Greater Earthen Fury", eSpellType.DamageAdd, eSpellTarget.REALM, 11, 40, 14)),
            (earth, Spell(1041, "Earthen Rage", eSpellType.DamageAdd, eSpellTarget.GROUP, 11, 40, 14)),
            (earth, Spell(1051, "Buffer of Earth", eSpellType.ArmorAbsorptionBuff, eSpellTarget.SELF, 21, 8)),
            (earth, Spell(1052, "Buffer of Stone", eSpellType.ArmorAbsorptionBuff, eSpellTarget.SELF, 21, 8)),
        };

        var families = SpellFamilyTable.Build(pairs);
        ushort Family(int id) => families.Single(entry => entry.InternalId == id).FamilyId;

        Assert.That(Family(1001), Is.EqualTo(Family(1002)), "base and enhanced shield");
        Assert.That(Family(1003), Is.EqualTo(Family(1001)), "shield ranks");
        Assert.That(Family(1004), Is.EqualTo(Family(1001)), "base and spec armor factor");

        Assert.That(Family(1012), Is.EqualTo(Family(1011)), "Earthen Power ranks");
        Assert.That(Family(1013), Is.EqualTo(Family(1011)), "Earthen Power ranks");
        Assert.That(Family(1021), Is.EqualTo(Family(1011)), "Power and Burst are ranks of the same spell");
        Assert.That(Family(1022), Is.EqualTo(Family(1011)), "Earthen Burst ranks");
        Assert.That(Family(1031), Is.EqualTo(Family(1011)), "Power and Fury are ranks of the same spell");
        Assert.That(Family(1032), Is.EqualTo(Family(1011)), "Earthen Fury ranks");
        Assert.That(Family(1041), Is.Not.EqualTo(Family(1011)), "group Earthen Rage stays separate");
        Assert.That(Family(1052), Is.EqualTo(Family(1051)), "Buffer of Earth and Stone");
    }

    [Test]
    public void SameEffectTargetAndDamageShareAFamilyWhateverTheNameOrDataGroup()
    {
        var line = new SpellLine("Test Line", "Test Line", 90, "Test", false);
        var first = Spell(3001, "Minor Example", eSpellType.DirectDamage, eSpellTarget.ENEMY, 1, 1, 10);
        var second = Spell(3002, "Greater Example", eSpellType.DirectDamage, eSpellTarget.ENEMY, 2, 2, 10);
        var families = SpellFamilyTable.Build(new[] { (line, first), (line, second) });
        Assert.That(families[0].FamilyId, Is.EqualTo(families[1].FamilyId));
    }

    [Test]
    public void DifferentEffectTargetOrDamageStaysSeparate()
    {
        var line = new SpellLine("Test Line", "Test Line", 90, "Test", false);
        var reference = Spell(3101, "Example Direct Damage", eSpellType.DirectDamage, eSpellTarget.ENEMY, 1, 1, 10);
        var otherType = Spell(3102, "Example Damage Over Time", eSpellType.DamageOverTime, eSpellTarget.ENEMY, 1, 1, 10);
        var otherDamage = Spell(3103, "Example Cold Direct Damage", eSpellType.DirectDamage, eSpellTarget.ENEMY, 1, 1, 11);
        var otherTarget = Spell(3104, "Example Group Direct Damage", eSpellType.DirectDamage, eSpellTarget.GROUP, 1, 1, 10);
        var area = Spell(3105, "Example Area Direct Damage", eSpellType.DirectDamage, eSpellTarget.ENEMY, 1, 1, 10, radius: 350);
        var families = SpellFamilyTable.Build(new[] { (line, reference), (line, otherType), (line, otherDamage), (line, otherTarget), (line, area) });
        ushort Family(int id) => families.Single(entry => entry.InternalId == id).FamilyId;
        Assert.That(Family(3102), Is.Not.EqualTo(Family(3101)), "different SpellType");
        Assert.That(Family(3103), Is.Not.EqualTo(Family(3101)), "different damage type");
        Assert.That(Family(3104), Is.Not.EqualTo(Family(3101)), "different target");
        Assert.That(Family(3105), Is.Not.EqualTo(Family(3101)), "area and single target");
    }

    [Test]
    public void TheSameSpellNameInAnotherLineIsAnotherFamily()
    {
        var earth = new SpellLine("Path of Earth", "Path of Earth", 86, "Earth Magic", false);
        var other = new SpellLine("Other Earth", "Other Earth", 87, "Earth Magic", false);
        var a = Spell(2001, "Diamond Shield", eSpellType.BaseArmorFactorBuff, eSpellTarget.SELF, 1, 1);
        var b = Spell(2002, "Diamond Shield", eSpellType.BaseArmorFactorBuff, eSpellTarget.SELF, 1, 1);
        var families = SpellFamilyTable.Build(new[] { (earth, a), (other, b) });
        Assert.That(families[0].FamilyId, Is.Not.EqualTo(families[1].FamilyId));
    }
}
