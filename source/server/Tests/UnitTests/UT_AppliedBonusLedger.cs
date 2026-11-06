using DOL.GS;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-06: a sorcerer with two paladins in the group ended with an endurance regeneration bonus of -270.</summary>
    [TestFixture]
    public class UT_AppliedBonusLedger
    {
        private const eProperty Regen = eProperty.EnduranceRegenerationAmount;

        private static void Start(PropertyIndexer bonus, AppliedBonusLedger effect, int value)
        {
            bonus[Regen] += value;
            effect.Record(bonus, Regen, value);
        }

        [Test]
        public void AnEffectTakesBackWhatItAppliedOnce()
        {
            var bonus = new PropertyIndexer();
            var chant = new AppliedBonusLedger();
            Start(bonus, chant, 5);
            chant.Revert();
            chant.Revert();
            Assert.That(bonus[Regen], Is.EqualTo(0));
        }

        [Test]
        public void TwoCastersOfOneChantReplacingEachOtherNeverDriveTheBonusBelowZero()
        {
            var bonus = new PropertyIndexer();
            var first = new AppliedBonusLedger();
            Start(bonus, first, 5);                       // the first paladin's chant starts: +5

            // The second paladin's pulse replaces it as a renewal: never started, it takes over the +5.
            var second = new AppliedBonusLedger();
            second.TakeOver(first);
            // The first one's next pulse replaces that in turn.
            var third = new AppliedBonusLedger();
            third.TakeOver(second);

            // The replaced instances are ended or cancelled one after the other (the rotation of the chants): nothing to take back.
            first.Revert();
            second.Revert();
            Assert.That(bonus[Regen], Is.EqualTo(5), "the live effect still holds its bonus");

            third.Revert();
            third.Revert();
            Assert.That(bonus[Regen], Is.EqualTo(0));
        }

        [Test]
        public void ARenewalBeforeTheQueuedStartStillOwnsTheBonus()
        {
            // The list already holds the renewal when the start of the effect it replaced finally runs from the queue.
            var bonus = new PropertyIndexer();
            var first = new AppliedBonusLedger();
            var second = new AppliedBonusLedger();
            second.TakeOver(first);   // renewal: nothing recorded yet
            Start(bonus, first, 5);   // the queued start of the replaced effect
            first.Revert();           // the replaced effect ends: it takes back nothing
            Assert.That(bonus[Regen], Is.EqualTo(5));
            second.Revert();
            Assert.That(bonus[Regen], Is.EqualTo(0), "the renewal takes back what the replaced effect applied");
        }

        [Test]
        public void ADisabledEffectStartedAgainAppliesItsBonusAgain()
        {
            var bonus = new PropertyIndexer();
            var chant = new AppliedBonusLedger();
            Start(bonus, chant, 5);
            chant.Revert();            // disabled by a better effect
            Assert.That(bonus[Regen], Is.EqualTo(0));
            Start(bonus, chant, 5);    // enabled again
            Assert.That(bonus[Regen], Is.EqualTo(5));
            chant.Revert();
            Assert.That(bonus[Regen], Is.EqualTo(0));
        }
    }
}
