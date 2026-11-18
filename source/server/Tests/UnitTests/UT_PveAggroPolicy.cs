using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-18: a monster does not attack of its own accord an autonomous PvE bot below level 50 that is grey for it.</summary>
    [TestFixture]
    public class UT_PveAggroPolicy
    {
        private static ConColor ColorFor(int monsterLevel, int botLevel) =>
            ConLevels.GetConColor(ConLevels.GetConLevel(monsterLevel, botLevel));

        // The cases of 2026-11-18 (group hibernia-ff271e-048 and the others): a monster far above the bot does not attack it.
        [TestCase(8, 4, true, TestName = "Pixie scout 8 and a level 4 cleric")]
        [TestCase(8, 5, true)] [TestCase(8, 6, false)]
        [TestCase(9, 6, true)] [TestCase(9, 7, false)]
        [TestCase(18, 11, true, TestName = "Parthanan 18 and a level 11 bot")]
        [TestCase(18, 12, true)] [TestCase(18, 13, false)]
        [TestCase(30, 7, true, TestName = "Merucha 30 and a level 7 bot")]
        [TestCase(31, 5, true, TestName = "Alp luachra 31 and a level 5 bot")]
        [TestCase(31, 22, true)] [TestCase(31, 23, false)]
        [TestCase(5, 5, false)] [TestCase(5, 20, false)]
        public void AMonsterFarAboveABotIsGreyForIt(int monsterLevel, int botLevel, bool bothGrey) =>
            Assert.That(ColorFor(monsterLevel, botLevel) <= ConColor.GREY, Is.EqualTo(bothGrey));

        [TestCase(10, eAutonomousObjectiveKind.SoloPve, false, true)]
        [TestCase(10, eAutonomousObjectiveKind.GroupPve, false, true)]
        [TestCase(49, eAutonomousObjectiveKind.GroupPve, false, true)]
        [TestCase(50, eAutonomousObjectiveKind.GroupPve, false, false, TestName = "Level 50 bots are not covered")]
        [TestCase(30, eAutonomousObjectiveKind.RvR, false, false, TestName = "An RvR bot is not covered")]
        [TestCase(30, eAutonomousObjectiveKind.Battleground, false, false, TestName = "A battleground bot is not covered")]
        [TestCase(30, eAutonomousObjectiveKind.GroupPve, true, false, TestName = "A raid bot is not covered")]
        public void OnlyTheAutonomousPveBotsBelowLevelFiftyAreCovered(int level, eAutonomousObjectiveKind kind, bool inRaid, bool expected) =>
            Assert.That(AutonomousPveAggroPolicy.MonsterIgnoresBot(true, level, kind, inRaid, ConColor.GREY), Is.EqualTo(expected));

        [Test] public void ABotThatIsNotGreyForTheMonsterIsStillAttacked() =>
            Assert.That(AutonomousPveAggroPolicy.MonsterIgnoresBot(true, 10, eAutonomousObjectiveKind.SoloPve, false, ConColor.GREEN), Is.False);

        // Owner 2026-11-18: the monster a PvE bot pulls is woken (its brain runs only near a player or a bot it could attack).
        [TestCase(eAutonomousObjectiveKind.SoloPve, true)] [TestCase(eAutonomousObjectiveKind.GroupPve, true)]
        [TestCase(eAutonomousObjectiveKind.RvR, false, TestName = "An RvR bot's target is not woken")]
        [TestCase(eAutonomousObjectiveKind.Battleground, false, TestName = "A battleground bot's target is not woken")]
        public void OnlyThePveBotsWakeTheMonsterTheyPull(eAutonomousObjectiveKind objective, bool expected) =>
            Assert.That(AutonomousPveAggroPolicy.WakesPullTarget(objective), Is.EqualTo(expected));

        [Test] public void NothingToWakeIsNoProblem() =>
            Assert.DoesNotThrow(() => AutonomousPveAggroPolicy.WakeForPull(null, null));

        // Owner 2026-11-18: the aggro state leaves after six seconds out of combat, so a pull from far away is committed (for thirty) outdoors too.
        [TestCase(true, false, true, eAutonomousObjectiveKind.RvR, true, true, TestName = "In a dungeon every autonomous bot commits, as it always did")]
        [TestCase(true, false, false, eAutonomousObjectiveKind.SoloPve, true, true, TestName = "Outdoors a solo PvE bot commits")]
        [TestCase(true, false, false, eAutonomousObjectiveKind.GroupPve, true, true, TestName = "Outdoors a group PvE bot commits")]
        [TestCase(true, false, false, eAutonomousObjectiveKind.RvR, true, false, TestName = "Outdoors an RvR bot does not")]
        [TestCase(true, false, false, eAutonomousObjectiveKind.Battleground, true, false, TestName = "Outdoors a battleground bot does not")]
        [TestCase(true, true, false, eAutonomousObjectiveKind.SoloPve, true, false, TestName = "A player-led helper does not")]
        [TestCase(false, false, false, eAutonomousObjectiveKind.SoloPve, true, false, TestName = "A bot that is not autonomous does not")]
        [TestCase(true, false, false, eAutonomousObjectiveKind.SoloPve, false, false, TestName = "A dead target is not committed")]
        public void APullIsCommittedInADungeonAndOutdoorsOnlyForAPveBot(bool autonomous, bool playerLed, bool dungeon,
            eAutonomousObjectiveKind objective, bool targetAlive, bool expected) =>
            Assert.That(DOL.AI.Brain.BotBrain.CanCommitPull(autonomous, playerLed, dungeon, objective, targetAlive), Is.EqualTo(expected));

        [Test] public void AMonsterOfARealmIsNotCovered() =>
            Assert.That(AutonomousPveAggroPolicy.MonsterIgnoresBot(false, 10, eAutonomousObjectiveKind.SoloPve, false, ConColor.GREY), Is.False);
    }
}
