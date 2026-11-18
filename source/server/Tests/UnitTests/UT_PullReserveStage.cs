using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-18: two failed ranged attempts by the designated puller bring in the reserve puller (the highest level member with a
    /// single-target spell from a distance); two more fail and the party goes on as it always did.
    /// </summary>
    [TestFixture]
    public class UT_PullReserveStage
    {
        private const PullReserveStage.Stage Primary = PullReserveStage.Stage.Primary,
            Reserve = PullReserveStage.Stage.Reserve, Ordinary = PullReserveStage.Stage.Ordinary;

        [Test] public void TwoFailuresBringInTheReserveAndTwoMoreEndItsTurn()
        {
            var stage = new PullReserveStage();
            Assert.That(stage.Current, Is.EqualTo(Primary));
            Assert.That(stage.Note(reserveToTry: true), Is.EqualTo(Primary), "the first failure: the designated puller again");
            Assert.That(stage.Note(true), Is.EqualTo(Reserve), "the second failure: the reserve puller");
            Assert.That(stage.Note(true), Is.EqualTo(Reserve), "the reserve's first failure");
            Assert.That(stage.Note(true), Is.EqualTo(Ordinary), "the reserve's second failure: as it always did");
            Assert.That(stage.Note(true), Is.EqualTo(Ordinary), "and it stays there until a monster comes");
        }

        [Test] public void APartyWithNoReserveGoesOnAsItAlwaysDid()
        {
            var stage = new PullReserveStage();
            Assert.That(stage.Note(reserveToTry: false), Is.EqualTo(Primary));
            Assert.That(stage.Note(false), Is.EqualTo(Ordinary), "after two failures there is nobody else to try");
        }

        [Test] public void AMonsterThatCameStartsTheStagesAgain()
        {
            var stage = new PullReserveStage();
            stage.Note(true);
            stage.Note(true);
            Assert.That(stage.Current, Is.EqualTo(Reserve));
            stage.Reset();
            Assert.That(stage.Current, Is.EqualTo(Primary));
            Assert.That(stage.Note(true), Is.EqualTo(Primary), "a failure that is counted again from zero");
        }

        [Test] public void AReserveThatIsLostDuringItsTurnEndsTheTurnAfterTwoFailures()
        {
            var stage = new PullReserveStage();
            stage.Note(true);
            stage.Note(true);
            Assert.That(stage.Note(reserveToTry: false), Is.EqualTo(Reserve));
            Assert.That(stage.Note(false), Is.EqualTo(Ordinary));
        }

        private static Spell Make(string type, string target, int range, int radius = 0, int damage = 100, int level = 10) =>
            new(new DbSpell { Type = type, Target = target, Range = range, Radius = radius, Damage = damage }, level);

        [TestCase("DirectDamage", "Enemy", 1500, 0, true)]
        [TestCase("Lifedrain", "Enemy", 1000, 0, true)]
        [TestCase("DamageOverTime", "Enemy", 1200, 0, true)]
        [TestCase("Taunt", "Enemy", 1500, 0, true)]
        [TestCase("Taunt", "Enemy", 500, 0, false)]
        [TestCase("Taunt", "Enemy", 1500, 350, false)]
        [TestCase("Taunt", "Self", 1500, 0, false)]
        [TestCase("DirectDamage", "Enemy", 999, 0, false)]
        [TestCase("DirectDamage", "Enemy", 1500, 350, false)]
        [TestCase("Heal", "Realm", 1500, 0, false)]
        public void AReservePullSpellIsASingleTargetDamageOrTauntSpellFromADistance(string type, string target, int range, int radius, bool expected) =>
            Assert.That(AutonomousDefensivePull.IsReservePullSpell(Make(type, target, range, radius), 50), Is.EqualTo(expected));

        [Test] public void ASpellAboveTheMembersLevelIsNotAReserveSpell() =>
            Assert.That(AutonomousDefensivePull.IsReservePullSpell(Make("Taunt", "Enemy", 1500, level: 30), 10), Is.False);
    }
}
