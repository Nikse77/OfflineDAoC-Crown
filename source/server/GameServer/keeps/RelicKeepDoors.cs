using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.Keeps
{
    /// <summary>
    /// Owner 2026-12-08: "se le due porte designate sono aperte allora tutte le porte del keep sono aperte". In a relic keep, once
    /// gate 1 and one of the inner doors 10 and 11 are open (broken or opened), every other door of the keep opens too: posterns
    /// 3-6 and doors 7-9. On 2026-12-08 the raid at Dun Lamfhota had both open, and the bots massed at the east posterns and below
    /// the shrine with no path to the relic pad. When the condition stops holding (a repaired gate, a keep reset or retaken) the
    /// doors opened by this rule close again, unless they are really broken.
    /// </summary>
    public static class RelicKeepDoors
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(typeof(RelicKeepDoors));
        private static readonly object Sync = new();
        private static readonly HashSet<GameKeepDoor> Opened = new();
        private static bool _updating;

        public const int ClosedThresholdPercent = GameKeepDoor.DOOR_CLOSE_THRESHOLD;

        /// <summary>Door number inside its keep (the last two digits of the door id).</summary>
        public static int Number(GameKeepDoor door) => door.DoorId % 100;

        /// <summary>Gate 1 and one inner door open: every door of the relic keep opens. Pure.</summary>
        public static bool AllDoorsOpen(bool gateOpen, bool innerDoorOpen) => gateOpen && innerDoorOpen;

        /// <summary>A door that decides the rule: gate 1 and the inner doors 10 and 11. Pure.</summary>
        public static bool IsDeciding(int number) => number is 1 or 10 or 11;

        /// <summary>A door opened by the rule closes again unless it is really broken (an attackable door at or below the close threshold, 10%). Pure.</summary>
        public static bool ClosesAgain(bool attackable, int healthPercent) => !attackable || healthPercent > ClosedThresholdPercent;

        private static bool IsOpen(GameKeepDoor door) => !door.IsAlive || door.State == eDoorState.Open;

        /// <summary>Called when a door of a keep opens or closes.</summary>
        public static void Update(GameKeepDoor changed)
        {
            if (changed?.Component?.Keep is not RelicGameKeep keep || !IsDeciding(Number(changed)))
                return;
            lock (Sync)
            {
                if (_updating) return;
                _updating = true;
                try
                {
                    GameKeepDoor[] doors = keep.Doors.Values.ToArray();
                    bool open = AllDoorsOpen(doors.Any(d => Number(d) == 1 && IsOpen(d)),
                        doors.Any(d => Number(d) is 10 or 11 && IsOpen(d)));
                    var touched = new List<int>();
                    foreach (GameKeepDoor door in doors)
                    {
                        if (IsDeciding(Number(door)) || door.IsAlwaysOpenRelicDoor)
                            continue;
                        if (open && door.State != eDoorState.Open)
                        {
                            door.State = eDoorState.Open;
                            door.BroadcastDoorStatus();
                            Opened.Add(door);
                            touched.Add(Number(door));
                        }
                        else if (!open && Opened.Remove(door) && door.State == eDoorState.Open &&
                                 ClosesAgain(door.IsAttackableDoor, door.HealthPercent))
                        {
                            door.State = eDoorState.Closed;
                            door.BroadcastDoorStatus();
                            touched.Add(Number(door));
                        }
                    }
                    if (touched.Count > 0 && Log.IsInfoEnabled)
                        Log.Info($"{(open ? "RELIC_KEEP_DOORS_OPENED" : "RELIC_KEEP_DOORS_CLOSED")} keep=\"{keep.Name}\" " +
                                 $"keepId={keep.KeepID} doors={string.Join(",", touched)} by={Number(changed)}");
                }
                finally { _updating = false; }
            }
        }
    }
}
