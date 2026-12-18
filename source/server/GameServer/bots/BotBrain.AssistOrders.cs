using System;
using System.Threading;
using DOL.GS;

namespace DOL.AI.Brain
{
    /// <summary>
    /// Owner 2026-12-18 (companion Adaoalelle removed from the world at 21:58:36 by an ArgumentOutOfRangeException in
    /// RvrTargetPriority.PickTarget): bots think in parallel, and one bot's think turn gave assist orders straight to the
    /// other companions of the party (CompanionPvpEngagement.Observe, PlayerLedPullCoordinator.LeaderEngaged from
    /// IsWaiting or from a player's pet). The order ran the receiver's target choice on the caller's thread while the
    /// receiver could be thinking on its own, and the two threads shared the receiver's candidate lists.
    /// Now an assist order given from outside the receiver's own think turn is only posted: the receiver runs it at the
    /// start of its next think turn, which is brought forward to now. An order given during its own turn runs at once.
    /// The latest posted order wins.
    /// </summary>
    public partial class BotBrain
    {
        [ThreadStatic] private static BotBrain _thinkingOnThisThread;
        private GameLiving _pendingAssistTarget;

        /// <summary>The assist order posted for this brain's next think turn, or null.</summary>
        public GameLiving PendingAssistTarget => Volatile.Read(ref _pendingAssistTarget);

        /// <summary>True when <paramref name="receiver"/> is the brain thinking on this thread, so its order can run now. Pure.</summary>
        public static bool RunsOrderNow(BotBrain thinking, BotBrain receiver) => thinking != null && thinking == receiver;

        public override void Think()
        {
            BotBrain outer = _thinkingOnThisThread;
            _thinkingOnThisThread = this;
            try
            {
                GameLiving pending = Interlocked.Exchange(ref _pendingAssistTarget, null);
                if (pending != null)
                    AssistPlayerAttackNow(pending);
                EndRvrEscapeSprint();
                ThinkOwnTurn();
            }
            finally
            {
                _thinkingOnThisThread = outer;
            }
        }

        /// <summary>
        /// The player's party assists on <paramref name="target"/>. Runs now during this brain's own think turn;
        /// otherwise it is posted for the next turn (see the class summary).
        /// </summary>
        public void AssistPlayerAttack(GameLiving target)
        {
            if (target == null)
                return;
            if (RunsOrderNow(_thinkingOnThisThread, this))
            {
                AssistPlayerAttackNow(target);
                return;
            }
            Volatile.Write(ref _pendingAssistTarget, target);
            NextThinkTick = GameLoop.GameLoopTime;
        }
    }
}
