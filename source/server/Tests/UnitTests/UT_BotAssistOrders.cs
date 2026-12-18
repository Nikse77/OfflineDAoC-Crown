using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-18: an assist order given to a bot from another bot's think turn is posted and run on the receiver's
    /// own next turn, never on the caller's thread (companion crash in RvrTargetPriority.PickTarget, 21:58:36).
    /// </summary>
    [TestFixture]
    public class UT_BotAssistOrders
    {
        private static GameLiving Target() => (GameLiving)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

        [Test]
        public void AnOrderRunsAtOnceOnlyDuringTheReceiversOwnTurn()
        {
            var receiver = new BotBrain();
            var other = new BotBrain();
            Assert.Multiple(() =>
            {
                Assert.That(BotBrain.RunsOrderNow(receiver, receiver), Is.True, "the receiver is thinking");
                Assert.That(BotBrain.RunsOrderNow(other, receiver), Is.False, "another bot is thinking");
                Assert.That(BotBrain.RunsOrderNow(null, receiver), Is.False, "no bot is thinking (a command, a service)");
            });
        }

        [Test]
        public void AnOrderFromOutsideTheTurnIsPostedAndTheLatestWins()
        {
            var receiver = new BotBrain();
            GameLiving first = Target();
            GameLiving second = Target();

            receiver.AssistPlayerAttack(first);
            Assert.That(receiver.PendingAssistTarget, Is.SameAs(first));

            receiver.AssistPlayerAttack(second);
            Assert.That(receiver.PendingAssistTarget, Is.SameAs(second), "the latest order replaces the older one");

            receiver.AssistPlayerAttack(null);
            Assert.That(receiver.PendingAssistTarget, Is.SameAs(second), "a null order is ignored");
        }
    }
}
