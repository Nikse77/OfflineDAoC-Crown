namespace DOL.GS;

/// <summary>
/// Owner 2026-11-14: the monsters of the frontier zones (AutonomousFrontierRelease.IsFrontierZone: the four zones of each realm's
/// frontier) are neutral, like a yellow neutral of DAoC: they never attack first, and fight back when attacked. Only monsters (no
/// realm) with the standard mob brain: keep guards, pets and the other brains with an aggro rule of their own are untouched. The
/// same rule tells the bots' route-threat checks that such a monster is no threat.
/// </summary>
public static class FrontierNeutralMobs
{
    /// <summary>Pure rule: a monster with no realm standing in a frontier zone does not attack first.</summary>
    public static bool IsNeutral(eRealm realm, ushort region, ushort? zone) =>
        realm == eRealm.None && zone is ushort id && AutonomousFrontierRelease.IsFrontierZone(region, id);

    public static bool IsNeutral(GameNPC npc) =>
        npc != null && IsNeutral(npc.Realm, npc.CurrentRegionID, npc.CurrentZone?.ID);
}
