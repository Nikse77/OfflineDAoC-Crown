using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-27: a battleground bot chooses its teleporter once and keeps it for the whole trip.</summary>
    [TestFixture]
    public class UT_BattlegroundPorterChoice
    {
        [Test]
        public void AUsableChosenTeleporterIsKeptEvenWhenAnotherIsNearer()
        {
            GameNPC chosen = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
            GameNPC nearest = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
            Assert.That(AutonomousWorldBotController.ChooseTeleporter(chosen, nearest, true), Is.SameAs(chosen));
        }

        [Test]
        public void AnUnusableChosenTeleporterIsReplacedByTheNearest()
        {
            GameNPC chosen = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
            GameNPC nearest = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
            Assert.That(AutonomousWorldBotController.ChooseTeleporter(chosen, nearest, false), Is.SameAs(nearest));
        }
    }
}
