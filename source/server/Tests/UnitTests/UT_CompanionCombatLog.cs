using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_CompanionCombatLog
    {
        private sealed record Node(string Name, bool Companion, Node Owner);

        private static bool Hides(Node start) => CompanionCombatLog.Contains(start, node => node.Companion, node => node.Owner);

        [Test]
        public void ACompanionAndThePetOfACompanionAreHiddenButARealPetIsNot()
        {
            var player = new Node("player", false, null);
            var companion = new Node("companion", true, player);
            var companionPet = new Node("pet of the companion", false, companion);
            var companionPetPet = new Node("pet of that pet", false, companionPet);
            var realPet = new Node("pet of the player", false, player);
            Assert.Multiple(() =>
            {
                Assert.That(Hides(companion), Is.True);
                Assert.That(Hides(companionPet), Is.True);
                Assert.That(Hides(companionPetPet), Is.True);
                Assert.That(Hides(realPet), Is.False, "the owner's own pets keep their messages");
                Assert.That(Hides(player), Is.False);
                Assert.That(Hides(null), Is.False);
            });
        }

        [Test]
        public void ALoopOfOwnersEndsAfterSixteenSteps()
        {
            Node a = new("a", false, null), b = new("b", false, a);
            Node looped = a with { Owner = b };
            Assert.That(Hides(looped), Is.False);
        }
    }
}
