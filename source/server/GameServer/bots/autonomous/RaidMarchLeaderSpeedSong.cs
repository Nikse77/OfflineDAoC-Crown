using System;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-12: the speed song a raid's march leader receives from a Minstrel, Bard or Skald is reduced while it
    /// leads; the base speed is the floor. Pure rules, tested.
    /// </summary>
    public static class RaidMarchLeaderSpeedSong
    {
        public static bool IsSpeedSongClass(int classId) =>
            classId == (int) eCharacterClass.Minstrel ||
            classId == (int) eCharacterClass.Bard ||
            classId == (int) eCharacterClass.Skald;

        public static double Multiplier(double songMultiplier, int reductionPercent)
        {
            if (reductionPercent <= 0)
                return songMultiplier;

            double reduction = Math.Clamp(reductionPercent, 0, 100) / 100.0;
            return Math.Max(1.0, songMultiplier * (1.0 - reduction));
        }
    }
}
