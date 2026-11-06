using DOL.GS;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-06: a sorcerer with two paladins in the group ended with an endurance regeneration bonus of -270.</summary>
    [TestFixture]
    public class UT_StatBonusBook
    {
        private const eProperty Regen = eProperty.EnduranceRegenerationAmount;
        private const eBuffBonusCategory Base = eBuffBonusCategory.BaseBuff;
        private const int Chant = 1085;

        [Test]
        public void TheBonusIsAppliedOncePerSpellWhoeverCastsIt()
        {
            var book = new StatBonusBook();
            var bonus = new PropertyIndexer();
            Assert.That(book.TryApply(Chant, Regen, Base, bonus, 5), Is.True);
            Assert.That(book.TryApply(Chant, Regen, Base, bonus, 5), Is.False, "the second paladin's pulse renews it");
            Assert.That(bonus[Regen], Is.EqualTo(5));
        }

        [Test]
        public void TheBonusStaysWhileAnotherLiveEffectOfTheSpellHoldsIt()
        {
            var book = new StatBonusBook();
            var bonus = new PropertyIndexer();
            book.TryApply(Chant, Regen, Base, bonus, 5);
            Assert.That(book.TryRelease(Chant, Regen, Base, bonus, () => true), Is.False, "the other paladin's effect is still live");
            Assert.That(bonus[Regen], Is.EqualTo(5));
            Assert.That(book.TryRelease(Chant, Regen, Base, bonus, () => false), Is.True);
            Assert.That(bonus[Regen], Is.EqualTo(0));
        }

        [Test]
        public void EndingMoreOftenThanStartingNeverGoesBelowZero()
        {
            var book = new StatBonusBook();
            var bonus = new PropertyIndexer();
            book.TryApply(Chant, Regen, Base, bonus, 5);
            for (int i = 0; i < 6; i++)
                book.TryRelease(Chant, Regen, Base, bonus, () => false);
            Assert.That(bonus[Regen], Is.EqualTo(0));
        }

        [Test]
        public void AQueuedStopBehindANewStartKeepsTheBonusAndTheQueuedStartFindsItInPlace()
        {
            var book = new StatBonusBook();
            var bonus = new PropertyIndexer();
            book.TryApply(Chant, Regen, Base, bonus, 5);
            // The old effect stops while the new one is already in the list (its start is still queued): the bonus stays.
            book.TryRelease(Chant, Regen, Base, bonus, () => true);
            // The queued start of the new effect finds the bonus in place.
            Assert.That(book.TryApply(Chant, Regen, Base, bonus, 5), Is.False);
            Assert.That(bonus[Regen], Is.EqualTo(5));
        }

        [Test]
        public void DifferentSpellsAreKeptApart()
        {
            var book = new StatBonusBook();
            var bonus = new PropertyIndexer();
            book.TryApply(Chant, Regen, Base, bonus, 5);
            book.TryApply(8080, Regen, Base, bonus, 3);
            Assert.That(bonus[Regen], Is.EqualTo(8));
            book.TryRelease(Chant, Regen, Base, bonus, () => false);
            Assert.That(bonus[Regen], Is.EqualTo(3));
        }
    }
}
