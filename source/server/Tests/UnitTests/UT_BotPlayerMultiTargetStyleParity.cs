using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.Spells;
using DOL.GS.Styles;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots share the multi-target style rules.</summary>
    [TestFixture]
    public class UT_BotPlayerMultiTargetStyleParity
    {
        [Test]
        public void MultiTargetCountHandlesShieldSwipeAndProc()
        {
            Style shieldSwipe = new(new DbStyle { Name = "Shield Swipe", ID = 600, StyleID = 600, SpecKeyName = Specs.Sword }, null);
            Style procStyle = ProcStyle(379, 2);
            Style normalStyle = new(new DbStyle { Name = "Normal", ID = 1, StyleID = 1, SpecKeyName = Specs.Sword }, null);

            Assert.Multiple(() =>
            {
                Assert.That(AttackComponent.MultiTargetCount(null), Is.EqualTo(0));
                Assert.That(AttackComponent.MultiTargetCount(shieldSwipe), Is.EqualTo(255));
                Assert.That(AttackComponent.MultiTargetCount(procStyle), Is.EqualTo(2));
                Assert.That(AttackComponent.MultiTargetCount(normalStyle), Is.EqualTo(0));
            });
        }

        private static Style ProcStyle(int styleId, double value)
        {
            Style style = new(new DbStyle { Name = "Multi", ID = styleId, StyleID = styleId, SpecKeyName = Specs.Sword }, null);
            Spell spell = (Spell)RuntimeHelpers.GetUninitializedObject(typeof(Spell));
            SetField(spell, "m_spelltype", eSpellType.MultiTarget);
            SetField(spell, "m_value", value);
            style.Procs.Add(new StyleProcInfo(spell, 0, 100));
            return style;
        }

        private static void SetField(object target, string name, object value) =>
            target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(target, value);
    }
}
