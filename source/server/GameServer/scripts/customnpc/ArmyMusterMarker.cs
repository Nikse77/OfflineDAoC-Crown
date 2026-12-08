using DOL.AI.Brain;

namespace DOL.GS.Scripts
{
    /// <summary>
    /// Owner 2026-12-08: the placeholder of an RvR army muster (opening muster outside a portal keep or a border keep, the relic
    /// raid's regroup outside a relic keep). The server places it once (<see cref="ArmyMusterPoints"/>) and saves it; a GM moves it
    /// with /mob movehere and the next muster uses the new place. Players never see it (stealthed, hidden in GamePlayer.CanDetect;
    /// GMs see stealthed objects), it cannot be attacked and it has no AI. Its PackageID names the muster it marks.
    /// </summary>
    public class ArmyMusterMarker : GameNPC
    {
        public const string DisplayName = "Army muster point";

        public override bool IsAttackable => false;

        public override bool AddToWorld()
        {
            Flags |= eFlags.STEALTH | eFlags.PEACE;
            SetOwnBrain(new BlankBrain());
            if (!base.AddToWorld())
                return false;
            ArmyMusterPoints.Register(this);
            return true;
        }

        public override bool RemoveFromWorld()
        {
            ArmyMusterPoints.Unregister(this);
            return base.RemoveFromWorld();
        }
    }
}
