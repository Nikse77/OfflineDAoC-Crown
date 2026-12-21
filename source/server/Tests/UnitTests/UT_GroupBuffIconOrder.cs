using System.Collections.Generic;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-21: the BUFFS window shows base buffs, then spec buffs, then other buffs, then negative effects.</summary>
    [TestFixture]
    public class UT_GroupBuffIconOrder
    {
        [Test]
        public void BaseThenSpecBuffsAlwaysInTheSameOrderThenOtherBuffsThenNegatives()
        {
            // In start order: a refreshed base AF arrived last.
            var effects = new List<(eEffect Type, bool Positive)>
            {
                (eEffect.DamageOverTime, false),
                (eEffect.AcuityBuff, true),
                (eEffect.MeleeHasteBuff, true),
                (eEffect.DexQuickBuff, true),
                (eEffect.StrengthBuff, true),
                (eEffect.HeatResistBuff, true),
                (eEffect.Snare, false),
                (eEffect.SpecAFBuff, true),
                (eEffect.StrengthConBuff, true),
                (eEffect.QuicknessBuff, true),
                (eEffect.DexterityBuff, true),
                (eEffect.ConstitutionBuff, true),
                (eEffect.BaseAFBuff, true),
            };

            List<(eEffect Type, bool Positive)> ordered = GroupBuffIconOrder.Order(effects, e => e.Type, e => e.Positive);

            Assert.That(ordered.ConvertAll(e => e.Type), Is.EqualTo(new[]
            {
                eEffect.BaseAFBuff, eEffect.StrengthBuff, eEffect.ConstitutionBuff, eEffect.DexterityBuff, eEffect.QuicknessBuff,
                eEffect.SpecAFBuff, eEffect.StrengthConBuff, eEffect.DexQuickBuff, eEffect.AcuityBuff,
                eEffect.MeleeHasteBuff, eEffect.HeatResistBuff,
                eEffect.DamageOverTime, eEffect.Snare,
            }));
        }

        [Test]
        public void ABuffTypeOnANegativeEffectGoesWithTheNegatives()
        {
            Assert.That(GroupBuffIconOrder.Rank(eEffect.StrengthBuff, false), Is.EqualTo(GroupBuffIconOrder.NegativeRank));
        }
    }
}
