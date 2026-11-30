using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.Keeps;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots receive the same keep damage bonus.</summary>
    [TestFixture]
    public class UT_BotPlayerKeepDamageParity
    {
        [Test]
        public void KeepDamageBonusAppliesToPlayerAndBotWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(AttackComponent.AppliesKeepDamage(player), Is.True);
                Assert.That(AttackComponent.AppliesKeepDamage(bot), Is.True);
                Assert.That(AttackComponent.AppliesKeepDamage(npc), Is.False);
            });
        }

        [Test]
        public void BotKeepDamageBonusScalesDamageAndStyleDamage()
        {
            KeepDamageBot bot = (KeepDamageBot)RuntimeHelpers.GetUninitializedObject(typeof(KeepDamageBot));
            GameKeepComponent keep = (GameKeepComponent)RuntimeHelpers.GetUninitializedObject(typeof(GameKeepComponent));
            AttackData ad = new()
            {
                Attacker = bot,
                Target = keep,
                AttackResult = eAttackResult.HitUnstyled,
                Damage = 100,
                StyleDamage = 50,
            };

            AttackComponent.ApplyKeepDamage(bot, ad);

            Assert.Multiple(() =>
            {
                Assert.That(ad.Damage, Is.EqualTo(150));
                Assert.That(ad.StyleDamage, Is.EqualTo(75));
            });
        }

        private sealed class KeepDamageBot : GameBot
        {
            private KeepDamageBot() : base((OfflineWorldBotRecord)null) { }
            public override int GetModified(eProperty property) =>
                property is eProperty.KeepDamage ? 50 : 0;
        }
    }
}
