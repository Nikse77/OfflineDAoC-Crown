using DOL.AI.Brain;

namespace DOL.GS
{
    /// <summary>
    /// Inert compatibility controller for the three Hibernia database rows that
    /// reference DOL.GS.ParthananFarmController. The Parthanan farm event is
    /// intentionally disabled: this NPC only prevents the missing-class startup
    /// error and does nothing else.
    /// </summary>
    public class ParthananFarmController : GameNPC
    {
        public override bool IsVisibleToPlayers => true;

        public ParthananFarmController() : base(new ParthananFarmControllerBrain()) { }
    }
}

namespace DOL.AI.Brain
{
    /// <summary>
    /// Inert brain: it keeps the Parthanan farm controller dormant and never
    /// starts the farm, sacrifice or boss cycle.
    /// </summary>
    public class ParthananFarmControllerBrain : APlayerVicinityBrain
    {
        public ParthananFarmControllerBrain() : base()
        {
            ThinkInterval = 1000;
        }

        public override void Think() { }

        public override void KillFSM() { }
    }
}
