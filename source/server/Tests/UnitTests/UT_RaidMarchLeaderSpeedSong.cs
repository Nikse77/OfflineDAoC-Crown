using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-12: the march leader's speed song is reduced, never below the base speed.</summary>
    [TestFixture]
    public class UT_RaidMarchLeaderSpeedSong
    {
        [TestCase(2.50, 15, 2.1250)]
        [TestCase(2.50, 0, 2.5000)]
        [TestCase(2.50, 100, 1.0000)]
        [TestCase(2.50, 150, 1.0000)]
        [TestCase(2.50, -10, 2.5000)]
        [TestCase(1.89, 15, 1.6065)]
        [TestCase(1.44, 15, 1.2240)]
        [TestCase(1.44, 100, 1.0000)]
        public void ThePenaltyReducesTheSongAndNeverGoesBelowTheBase(double song, int percent, double expected) =>
            Assert.That(RaidMarchLeaderSpeedSong.Multiplier(song, percent), Is.EqualTo(expected).Within(0.0001));

        [TestCase((int) eCharacterClass.Minstrel, true)]
        [TestCase((int) eCharacterClass.Bard, true)]
        [TestCase((int) eCharacterClass.Skald, true)]
        [TestCase((int) eCharacterClass.Cleric, false)]
        [TestCase((int) eCharacterClass.Paladin, false)]
        [TestCase(0, false)]
        public void OnlyTheThreeSpeedSongClassesArePenalised(int classId, bool expected) =>
            Assert.That(RaidMarchLeaderSpeedSong.IsSpeedSongClass(classId), Is.EqualTo(expected));
    }
}
