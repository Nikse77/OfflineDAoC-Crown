using System.Collections.Generic;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-22: /buffgroup casts eight buffs, and only the ones a member lacks.</summary>
    [TestFixture]
    public class UT_GroupBuffPlan
    {
        private static Spell NewSpell(eSpellType type, string target = "Realm", double value = 0, int level = 1, int pulse = 0) =>
            new(new DOL.Database.DbSpell { Type = type.ToString(), Target = target, Value = value, Pulse = pulse }, level);

        [TestCase(eSpellType.DexterityQuicknessBuff, true)]
        [TestCase(eSpellType.StrengthConstitutionBuff, true)]
        [TestCase(eSpellType.AcuityBuff, true)]
        [TestCase(eSpellType.SpecArmorFactorBuff, true)]
        [TestCase(eSpellType.ConstitutionBuff, true)]
        [TestCase(eSpellType.StrengthBuff, true)]
        [TestCase(eSpellType.DexterityBuff, true)]
        [TestCase(eSpellType.BaseArmorFactorBuff, true)]
        [TestCase(eSpellType.CombatSpeedBuff, false)]
        [TestCase(eSpellType.DamageAdd, false)]
        [TestCase(eSpellType.HeatResistBuff, false)]
        [TestCase(eSpellType.EnduranceRegenBuff, false)]
        public void OnlyTheEightBuffsAreCast(eSpellType type, bool expected) =>
            Assert.That(GroupBuffPlan.IsGroupBuff(NewSpell(type)), Is.EqualTo(expected));

        [Test]
        public void SelfPetAndPulsingVersionsAreLeftOut()
        {
            Assert.That(GroupBuffPlan.IsGroupBuff(NewSpell(eSpellType.SpecArmorFactorBuff, "Self")), Is.False);
            Assert.That(GroupBuffPlan.IsGroupBuff(NewSpell(eSpellType.StrengthConstitutionBuff, "Pet")), Is.False);
            Assert.That(GroupBuffPlan.IsGroupBuff(NewSpell(eSpellType.SpecArmorFactorBuff, "Realm", pulse: 1)), Is.False);
            Assert.That(GroupBuffPlan.IsGroupBuff(null), Is.False);
        }

        [TestCase(eSpellType.ConstitutionBuff, false)]
        [TestCase(eSpellType.DexterityBuff, false)]
        [TestCase(eSpellType.StrengthBuff, false)]
        [TestCase(eSpellType.BaseArmorFactorBuff, false)]
        [TestCase(eSpellType.DexterityQuicknessBuff, true)]
        [TestCase(eSpellType.StrengthConstitutionBuff, true)]
        [TestCase(eSpellType.AcuityBuff, true)]
        [TestCase(eSpellType.SpecArmorFactorBuff, true)]
        public void EachBuffIsBaseOrSpec(eSpellType type, bool spec)
        {
            Assert.That(GroupBuffPlan.IsGroupBuff(NewSpell(type), eGroupBuffSet.Spec), Is.EqualTo(spec));
            Assert.That(GroupBuffPlan.IsGroupBuff(NewSpell(type), eGroupBuffSet.Base), Is.EqualTo(!spec));
        }

        [TestCase(eGroupBuffSet.Base)]
        [TestCase(eGroupBuffSet.Spec)]
        public void OtherBuffsAreInNeitherSet(eGroupBuffSet set) =>
            Assert.That(GroupBuffPlan.IsGroupBuff(NewSpell(eSpellType.CombatSpeedBuff), set), Is.False);

        [TestCase(null, true, eGroupBuffSet.All)]
        [TestCase("base", true, eGroupBuffSet.Base)]
        [TestCase("SPEC", true, eGroupBuffSet.Spec)]
        [TestCase("other", false, eGroupBuffSet.All)]
        public void TheArgumentChoosesTheSet(string argument, bool known, eGroupBuffSet expected)
        {
            Assert.That(GroupBuffPlan.TryParseSet(argument, out eGroupBuffSet set), Is.EqualTo(known));
            Assert.That(set, Is.EqualTo(expected));
        }

        [Test]
        public void TheStrongestVersionWins()
        {
            Spell weak = NewSpell(eSpellType.StrengthBuff, value: 20, level: 10);
            Spell strong = NewSpell(eSpellType.StrengthBuff, value: 48, level: 40);
            Assert.That(GroupBuffPlan.IsStronger(weak, null), Is.True);
            Assert.That(GroupBuffPlan.IsStronger(strong, weak), Is.True);
            Assert.That(GroupBuffPlan.IsStronger(weak, strong), Is.False);
        }

        [Test]
        public void TheCastersDexterityComesFirstAndTheArmorLast()
        {
            string[] targets = ["me", "a", "b"];
            eSpellType[] known = [eSpellType.SpecArmorFactorBuff, eSpellType.DexterityBuff, eSpellType.StrengthConstitutionBuff, eSpellType.DexterityQuicknessBuff];
            HashSet<(string, eSpellType)> done = new();
            List<(string, eSpellType)> order = new();

            while (GroupBuffPlan.TryNext(targets, targets[0], known, (member, buff) => !done.Contains((member, buff)),
                out string target, out eSpellType type))
            {
                done.Add((target, type));
                order.Add((target, type));
            }

            Assert.That(order, Is.EqualTo(new[]
            {
                ("me", eSpellType.DexterityBuff), ("me", eSpellType.DexterityQuicknessBuff),
                ("a", eSpellType.DexterityQuicknessBuff), ("b", eSpellType.DexterityQuicknessBuff),
                ("me", eSpellType.StrengthConstitutionBuff), ("a", eSpellType.StrengthConstitutionBuff), ("b", eSpellType.StrengthConstitutionBuff),
                ("a", eSpellType.DexterityBuff), ("b", eSpellType.DexterityBuff),
                ("me", eSpellType.SpecArmorFactorBuff), ("a", eSpellType.SpecArmorFactorBuff), ("b", eSpellType.SpecArmorFactorBuff)
            }));
        }

        [Test]
        public void NobodyNeedsAnything() =>
            Assert.That(GroupBuffPlan.TryNext(new[] { "me" }, "me", new[] { eSpellType.StrengthBuff }, (_, _) => false, out string _, out _), Is.False);
    }
}
