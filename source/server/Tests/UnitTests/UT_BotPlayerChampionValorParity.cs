using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.PlayerClass;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots use the Champion Valor spec-debuff rule.</summary>
    [TestFixture]
    public class UT_BotPlayerChampionValorParity
    {
        [Test]
        public void PlayerAndBotChampionsUseChampionValorWhileNpcDoesNot()
        {
            ChampionPlayer player = (ChampionPlayer)RuntimeHelpers.GetUninitializedObject(typeof(ChampionPlayer));
            ChampionBot bot = (ChampionBot)RuntimeHelpers.GetUninitializedObject(typeof(ChampionBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(StatDebuffECSEffect.UsesChampionValor(player), Is.True);
                Assert.That(StatDebuffECSEffect.UsesChampionValor(bot), Is.True);
                Assert.That(StatDebuffECSEffect.UsesChampionValor(npc), Is.False);
            });
        }

        private sealed class ChampionPlayer : GamePlayer
        {
            private ChampionPlayer() : base(null, null) { }
            public override ICharacterClass CharacterClass => new ClassChampion();
        }

        private sealed class ChampionBot : GameBot
        {
            private ChampionBot() : base((OfflineWorldBotRecord)null) { }
            public override ICharacterClass CharacterClass => new ClassChampion();
        }
    }
}
