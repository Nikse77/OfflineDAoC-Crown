using DOL.AI.Brain;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-18: the RvR fight module, built like the epic boss module (bots/bossfight). It holds when a bot fights by the
    /// RvR rules and every threshold of those rules; <see cref="RvrFightTactics"/> holds the rules and BotBrain.RvrFight.cs the
    /// brain's side. The ordinary brain asks the module at a few fixed points (the aggro turn, the tank's protection pick, its
    /// assist, Guard and Intercept); when the module has nothing to say the ordinary rules apply, and outside RvR nothing changes.
    /// </summary>
    public static class RvrFightMode
    {
        /// <summary>An enemy this close to a protected member is closing in on it.</summary>
        public const int ProtectApproachRadius = 500;
        /// <summary>An enemy hitting a protected member from farther away is peeled only within this distance of the tank.</summary>
        public const int ProtectRangedReach = 1000;
        /// <summary>The assist target must be within this distance of the tank.</summary>
        public const int AssistReach = 1500;
        /// <summary>At most one RVR_TANK_PROTECT line of each action (peel, guard, intercept) per tank in this time.</summary>
        public const long TankProtectLogIntervalMilliseconds = 10_000;

        /// <summary>An enemy this much beyond its melee reach from a caster or healer is already on it.</summary>
        public const int EscapeContactMargin = 150;
        /// <summary>A caster or healer escapes behind a tank of its group within this distance; with none, it steps away.</summary>
        public const int EscapeTankReach = 1500;
        /// <summary>The fallback spot of an escape to a tank: this far straight behind the tank, on the side away from the enemy.</summary>
        public const int BehindTankDistance = 150;
        /// <summary>With no tank near, how far it steps away from the enemy.</summary>
        public const int EscapeAwayDistance = 500;
        /// <summary>
        /// Owner 2026-12-18 ("la fuga vorrei avesse una direzione più casuale"): an escape with no tank near turns at random up to
        /// this many degrees either side of straight away from the enemy...
        /// </summary>
        public const double EscapeAwayMaxTurnDegrees = 60;
        /// <summary>...and goes a random distance between this...</summary>
        public const int EscapeAwayMinDistance = 400;
        /// <summary>...and this.</summary>
        public const int EscapeAwayMaxDistance = 600;
        /// <summary>
        /// Owner 2026-12-18 ("la fuga verso il tank si può cambiare in una fuga laterale (90 gradi rispetto al tank) altrimenti il
        /// caster finisce nella mischia"): an escape to a tank goes to the tank's side, this many degrees off the line from the
        /// enemy through the tank, on the side the bot already stands...
        /// </summary>
        public const double TankSideTurnDegrees = 90;
        /// <summary>...give or take a random turn up to this...</summary>
        public const double TankSideMaxWobbleDegrees = 20;
        /// <summary>...at a random distance from the tank between this (out of its melee)...</summary>
        public const int TankSideMinDistance = 400;
        /// <summary>...and this.</summary>
        public const int TankSideMaxDistance = 500;
        /// <summary>A random spot whose navmesh floor lies farther than this from it is dropped for the straight spot.</summary>
        public const int EscapeFloorTolerance = 150;
        /// <summary>Owner 2026-12-18 ("uso di sprint nelle fughe"): an escaping bot sprints with more endurance than this percent.</summary>
        public const int EscapeSprintAboveEndurancePercent = 20;

        // ----- spread at the start of an inc (owner 2026-12-18: "il gruppo quando inizia l'inc non restasse nella linea di
        // intercettazione ma si allargasse un po'")

        /// <summary>A caster with a group member this close at the start of a fight is in a heap...</summary>
        public const int IncSpreadCrowdRadius = 150;
        /// <summary>...and steps sideways, across the line from the enemy to its group, a random distance from this...</summary>
        public const int IncSpreadMinDistance = 250;
        /// <summary>...to this.</summary>
        public const int IncSpreadMaxDistance = 350;
        /// <summary>One spread per fight: not again within this time.</summary>
        public const long IncSpreadIntervalMilliseconds = 30_000;
        /// <summary>The spread step is walked for at most this long.</summary>
        public const long IncSpreadWalkMilliseconds = 2_500;
        /// <summary>The enemy that starts the spread is within this: the bots' enemy search radius in the frontier
        /// (AutonomousWorldBotController.TargetSearchRadius), so the group opens while the enemy is still far.</summary>
        public const int IncSpreadEnemyReach = 5000;
        /// <summary>
        /// Owner 2026-12-18 ("mezz e root devono venire prima dello spostamento, ma di solito ci si vede da lontano"): the spread
        /// starts only while the enemy is farther than the caster's control range plus this...
        /// </summary>
        public const int IncSpreadRangeMargin = 200;
        /// <summary>...the control range being its longest mezz or root, or this for a caster with none.</summary>
        public const int IncSpreadDefaultCastRange = 1500;
        /// <summary>The group's middle is taken from the members within this of the caster.</summary>
        public const int IncSpreadGroupReach = 1500;

        // ----- melee flank (owner 2026-12-18: "stili posizionali")

        /// <summary>A melee attacker steps to this distance behind or beside its target (inside melee reach).</summary>
        public const int FlankDistance = 120;
        /// <summary>At most one flank move per bot in this time (a step to the near side on the way to the back is not counted).</summary>
        public const long FlankIntervalMilliseconds = 6_000;
        /// <summary>A flank step is walked for at most this long.</summary>
        public const long FlankWalkMilliseconds = 1_500;
        /// <summary>RVR_FLANK is logged at most this often per bot.</summary>
        public const long FlankLogIntervalMilliseconds = 30_000;
        /// <summary>At most one escape per bot in this time.</summary>
        public const long EscapeIntervalMilliseconds = 4_000;
        /// <summary>An escape is walked for at most this long before the bot fights again.</summary>
        public const long EscapeWalkMilliseconds = 3_000;
        /// <summary>This many escapes within <see cref="EscapeWindowMilliseconds"/>, with the enemy still on it, start a hold...</summary>
        public const int EscapesBeforeHold = 3;
        public const long EscapeWindowMilliseconds = 20_000;
        /// <summary>...during which it fights back as before (instant spells, weapon) instead of escaping.</summary>
        public const long EscapeHoldMilliseconds = 15_000;
        /// <summary>
        /// A healer heals before escaping, or stops its escape to heal, when the most hurt member of its group (itself included)
        /// is below this: the emergency of the epic boss module's walk to its place (owner 2026-12-18).
        /// </summary>
        public const int EmergencyHealBelowPercent = 40;
        /// <summary>A bot's RVR_MELEE_ESCAPE line at most this often (one clock each for escapes, holds and heals).</summary>
        public const long EscapeLogIntervalMilliseconds = 30_000;

        /// <summary>
        /// A bot fights by the RvR rules in the frontier, a battleground or a battle region: an autonomous gamebot, and (owner
        /// 2026-12-18: "vorrei che il nuovo modulo rvr fosse applicato anche ai companion") a companion in a player's group, the
        /// temporary helpers included. PvE keeps the ordinary rules.
        /// </summary>
        public static bool Applies(GameBot bot) =>
            bot != null && RvrFightTactics.FightsByRvrRules(bot.IsAutonomousWorldBot, bot.IsPlayerLedGroup,
                AutonomousWorldBotController.IsBattleground(bot));

        /// <summary>
        /// The casters and healers that keep away from melee in RvR: the classes that do so against an epic boss (spell-range
        /// casters, grouped Bards, Clerics, Druids, Healers) plus, in RvR only, every Shaman and every Bard (owner 2026-12-18:
        /// "Shaman non sa combattere in mischia", "solo rvr, anche il bardo"). Friars, Wardens and the other melee hybrids keep
        /// their ordinary rules.
        /// </summary>
        public static bool KeepsDistance(GameBot bot) =>
            bot?.CharacterClass != null &&
            RvrFightTactics.KeepsDistance(BossFightMode.KeepsDistance(bot), (eCharacterClass)bot.CharacterClass.ID);
    }
}
