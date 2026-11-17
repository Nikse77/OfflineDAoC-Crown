using System.Linq;
using DOL.GS;
using DOL.GS.PlayerClass;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-11-17: a level 50 companion carries the Realm Quartermaster's set, weapons at DPS 16.5, everything at quality 100.</summary>
[TestFixture]
public class UT_EndgameCompanionGear
{
    [Test]
    public void ACompanionHasFourteenPiecesOfArmourAndJewelry()
    {
        Assert.That(BotEquipment.EndgamePieceSlots, Has.Length.EqualTo(14));
        Assert.That(BotEquipment.EndgamePieceSlots.Distinct().Count(), Is.EqualTo(14));
    }

    [Test]
    public void ALevelFiftyWeaponHasDpsSixteenPointFive()
    {
        Assert.That(BotEquipment.EndgameWeaponDps, Is.EqualTo(165));
    }

    [Test]
    public void TheSetOfAClericReachesTheCapsOfStatsHitsPowerAndResists()
    {
        var plan = RealmQuartermaster.PlanFor(new ClassCleric(), BotEquipment.EndgamePieceSlots.Length);
        var pieces = plan.Select(piece => piece.AsEnumerable()).ToArray();
        Assert.That(plan.All(piece => piece.Length <= QuartermasterPlan.MaxLines), Is.True);
        Assert.That(QuartermasterPlan.TotalOf(pieces, eProperty.MaxHealth), Is.EqualTo(QuartermasterPlan.HitsCap));
        Assert.That(QuartermasterPlan.TotalOf(pieces, eProperty.MaxMana), Is.EqualTo(QuartermasterPlan.PowerFlatCap));
        foreach (eProperty resist in new[] { eProperty.Resist_Body, eProperty.Resist_Cold, eProperty.Resist_Crush, eProperty.Resist_Energy,
                     eProperty.Resist_Heat, eProperty.Resist_Matter, eProperty.Resist_Slash, eProperty.Resist_Spirit, eProperty.Resist_Thrust })
            Assert.That(QuartermasterPlan.TotalOf(pieces, resist), Is.EqualTo(QuartermasterPlan.ResistCap), resist.ToString());
        Assert.That(QuartermasterPlan.TotalOf(pieces, eProperty.Constitution), Is.EqualTo(QuartermasterPlan.StatCap));
    }

    [Test]
    public void AStaffOfAFocusCasterHasTheFocusAndAMeleeWeaponTheSkillOfItsKind()
    {
        var staff = RealmQuartermaster.WeaponLines(new ClassWizard(), eObjectType.Staff);
        Assert.That(staff.Any(line => line.Property == eProperty.AllFocusLevels && line.Value == QuartermasterPlan.FocusLevel), Is.True);
        var sword = RealmQuartermaster.WeaponLines(new ClassCleric(), eObjectType.Blunt);
        Assert.That(sword.Single().Property, Is.EqualTo(eProperty.AllMeleeWeaponSkills));
        Assert.That(sword.Single().Value, Is.EqualTo(QuartermasterPlan.SkillCap));
    }
}
