using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-17/18: the class rules of an RvR fight (see <see cref="RvrFightMode"/>), pure so they can be tested.
    /// <list type="bullet">
    /// <item>A tank protects first: only casters, healers and players, never another melee member; an enemy in melee reach of
    /// such a member first, one closing within <see cref="RvrFightMode.ProtectApproachRadius"/> second, one hitting it from range
    /// only within <see cref="RvrFightMode.ProtectRangedReach"/> of the tank.</item>
    /// <item>With nobody to protect it assists: the enemy most of its group's attackers are on, an enemy player or bot first; a
    /// door, keep guard or monster only when no enemy player or bot is near the tank (owner: "se non ci sono nemici va bene che
    /// picchi le porte").</item>
    /// </list>
    /// </summary>
    public static class RvrFightTactics
    {
        /// <summary>No threat on a protected member.</summary>
        public const int NoThreat = -1;

        /// <summary>Which targets of the attackers a tank may assist on.</summary>
        public enum AssistPool { None, EnemyCharacters, Others }

        /// <summary>Whom an RvR tank protects: players, healers and casters. Pure.</summary>
        public static bool IsProtectedVictim(bool victimIsPlayer, bool victimIsHealer, bool victimIsCaster) =>
            victimIsPlayer || victimIsHealer || victimIsCaster;

        /// <summary>
        /// How urgent an enemy on a protected member is: 0 in melee reach of it, 1 closing within
        /// <see cref="RvrFightMode.ProtectApproachRadius"/>, 2 farther but within <see cref="RvrFightMode.ProtectRangedReach"/>
        /// of the tank, otherwise <see cref="NoThreat"/>. Pure.
        /// </summary>
        public static int ThreatRank(float enemyToVictim, int enemyMeleeReach, float enemyToTank)
        {
            if (enemyToVictim <= enemyMeleeReach) return 0;
            if (enemyToVictim <= RvrFightMode.ProtectApproachRadius) return 1;
            if (enemyToTank <= RvrFightMode.ProtectRangedReach) return 2;
            return NoThreat;
        }

        /// <summary>
        /// Enemy players and bots the attackers are on come first; their other targets (doors, keep guards, monsters) only when
        /// no enemy player or bot is near the tank. Pure.
        /// </summary>
        public static AssistPool ChooseAssistPool(bool attackersOnEnemyCharacter, bool attackersOnOther, bool enemyCharacterNear) =>
            attackersOnEnemyCharacter ? AssistPool.EnemyCharacters :
            attackersOnOther && !enemyCharacterNear ? AssistPool.Others :
            AssistPool.None;

        /// <summary>The assist choice: the target with the most attackers on it, the nearest to the tank on a tie; -1 when there is none. Pure.</summary>
        public static int PickAssistIndex(IReadOnlyList<(int Attackers, float DistanceToTank)> options)
        {
            int best = -1;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Attackers <= 0) continue;
                if (best < 0 || options[i].Attackers > options[best].Attackers ||
                    options[i].Attackers == options[best].Attackers && options[i].DistanceToTank < options[best].DistanceToTank)
                    best = i;
            }
            return best;
        }
    }
}
