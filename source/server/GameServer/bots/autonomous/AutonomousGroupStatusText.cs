namespace DOL.GS
{
    /// <summary>
    /// The one-line text a party member carries while it travels in formation. Owner 2026-11-02: every member of a
    /// frontier patrol read "the party clears dungeon threats before advancing" while walking Emain in the open, and the
    /// phase column kept saying "Boarding frontier teleporter" for minutes after the crossing. The wording now follows
    /// what the party is really doing, and the phase follows the wording.
    /// </summary>
    public static class AutonomousGroupStatusText
    {
        public const string TravelingInFormation = "Traveling in group formation";

        // Owner 2026-11-25: the same hold writes a PvE log, an RvR log or a battleground log, never a shared one.
        public const string RvrHoldLog = "RVR_MARCH_GROUP_HOLD";
        public const string PveHoldLog = "PVE_GROUP_HOLD";
        public const string BattlegroundHoldLog = "BATTLEGROUND_GROUP_HOLD";
        public const string RvrHoldActivity = "Waiting for group members";
        public const string PveHoldActivity = "PvE: waiting for group members";
        public const string BattlegroundHoldActivity = "Battleground: waiting for group members";
        public const string RvrHelpLog = "RVR_MARCH_GROUP_HELP";
        public const string PveHelpLog = "PVE_GROUP_HELP";
        public const string BattlegroundHelpLog = "BATTLEGROUND_GROUP_HELP";
        public const string RvrHelpFightActivity = "Defending its own group";
        public const string PveHelpFightActivity = "PvE: defending its own group";
        public const string BattlegroundHelpFightActivity = "Battleground: defending its own group";
        public const string RvrHelpWalkActivity = "Going to help its own group";
        public const string PveHelpWalkActivity = "PvE: going to help its own group";
        public const string BattlegroundHelpWalkActivity = "Battleground: going to help its own group";

        public static string HoldLog(eAutonomousObjectiveKind kind) => kind switch
        {
            eAutonomousObjectiveKind.RvR => RvrHoldLog,
            eAutonomousObjectiveKind.Battleground => BattlegroundHoldLog,
            _ => PveHoldLog,
        };

        public static string HoldActivity(eAutonomousObjectiveKind kind) => kind switch
        {
            eAutonomousObjectiveKind.RvR => RvrHoldActivity,
            eAutonomousObjectiveKind.Battleground => BattlegroundHoldActivity,
            _ => PveHoldActivity,
        };

        public static string HelpLog(eAutonomousObjectiveKind kind) => kind switch
        {
            eAutonomousObjectiveKind.RvR => RvrHelpLog,
            eAutonomousObjectiveKind.Battleground => BattlegroundHelpLog,
            _ => PveHelpLog,
        };

        public static string HelpFightActivity(eAutonomousObjectiveKind kind) => kind switch
        {
            eAutonomousObjectiveKind.RvR => RvrHelpFightActivity,
            eAutonomousObjectiveKind.Battleground => BattlegroundHelpFightActivity,
            _ => PveHelpFightActivity,
        };

        public static string HelpWalkActivity(eAutonomousObjectiveKind kind) => kind switch
        {
            eAutonomousObjectiveKind.RvR => RvrHelpWalkActivity,
            eAutonomousObjectiveKind.Battleground => BattlegroundHelpWalkActivity,
            _ => PveHelpWalkActivity,
        };

        public static string ObjectiveName(eAutonomousObjectiveKind kind) => kind switch
        {
            eAutonomousObjectiveKind.RvR => "rvr",
            eAutonomousObjectiveKind.Battleground => "battleground",
            _ => "pve",
        };

        public static string Formation(string leader, eAutonomousObjectiveKind kind, bool dungeonCamp)
        {
            if (kind == eAutonomousObjectiveKind.RvR)
                return $"Keeping formation with {leader}; the party patrols the frontier as one";
            if (dungeonCamp)
                return $"Keeping formation with {leader}; the party clears dungeon threats before advancing";
            return $"Keeping formation with {leader}; the party advances to its next objective";
        }
    }
}
