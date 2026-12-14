using System.Collections;
using DOL.GS;
using DOL.GS.PacketHandler.Client.v168;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-14: "se c'è you examine, you target non serve".</summary>
    [TestFixture]
    public class UT_ExamineTargetLine
    {
        [Test]
        public void AnObjectWithExamineLinesSendsOnlyThem()
        {
            IList messages = new ArrayList { "You examine Bob. He is friendly." };
            IList sent = PlayerTargetHandler.WithTargetFallback(messages, () => "You target [Bob].");
            Assert.That(sent, Is.EqualTo(new[] { "You examine Bob. He is friendly." }));
        }

        [Test]
        public void AnObjectWithNothingToSayGetsYouTarget()
        {
            Assert.Multiple(() =>
            {
                Assert.That(PlayerTargetHandler.WithTargetFallback(new ArrayList(), () => "You target [the rock]."),
                    Is.EqualTo(new[] { "You target [the rock]." }));
                Assert.That(PlayerTargetHandler.WithTargetFallback(null, () => "You target [the rock]."),
                    Is.EqualTo(new[] { "You target [the rock]." }));
            });
        }

        [Test]
        public void ABotNamesItsClassAndRealm() => Assert.Multiple(() =>
        {
            Assert.That(GameBot.ExamineText("Bob", "He", "Cleric", false),
                Is.EqualTo("You examine Bob. He is a member of the Cleric class in your realm."));
            Assert.That(GameBot.ExamineText("Bob", "He", "Cleric", true),
                Is.EqualTo("You examine Bob. He is a member of the Cleric class in an enemy realm!"));
        });
    }
}
