using System;
using System.Collections.Generic;
using System.Numerics;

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
    /// <item>A caster or healer an enemy is on in melee escapes (owner 2026-12-18): a step away from the enemy, in a random
    /// direction within 90 degrees of straight away. At most one escape
    /// every <see cref="RvrFightMode.EscapeIntervalMilliseconds"/>; after <see cref="RvrFightMode.EscapesBeforeHold"/> escapes in
    /// <see cref="RvrFightMode.EscapeWindowMilliseconds"/> it fights back as before for <see cref="RvrFightMode.EscapeHoldMilliseconds"/>.
    /// A healer with a member of its group below <see cref="RvrFightMode.EmergencyHealBelowPercent"/> heals first (an instant heal
    /// while an enemy is on it), and stops an escape walk to heal.</item>
    /// </list>
    /// </summary>
    public static class RvrFightTactics
    {
        /// <summary>No threat on a protected member.</summary>
        public const int NoThreat = -1;

        /// <summary>Which targets of the attackers a tank may assist on.</summary>
        public enum AssistPool { None, EnemyCharacters, Others }

        /// <summary>Who fights by the RvR rules: an autonomous bot or a companion of a player, in an RvR area. Pure.</summary>
        public static bool FightsByRvrRules(bool autonomous, bool playerLed, bool inRvrArea) =>
            inRvrArea && (autonomous || playerLed);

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

        /// <summary>Whether a class keeps away from melee in RvR: the epic boss rule, or a Shaman or Bard. Pure.</summary>
        public static bool KeepsDistance(bool keepsDistanceAgainstBoss, eCharacterClass characterClass) =>
            keepsDistanceAgainstBoss || characterClass is eCharacterClass.Shaman or eCharacterClass.Bard;

        /// <summary>An enemy targeting a caster or healer is on it: within its melee reach plus <see cref="RvrFightMode.EscapeContactMargin"/>. Pure.</summary>
        public static bool IsMeleeContact(float enemyToBot, int enemyMeleeReach) =>
            enemyToBot <= enemyMeleeReach + RvrFightMode.EscapeContactMargin;

        /// <summary>
        /// An enemy fights in melee: its attack is on, it is not casting and it holds no ranged weapon. A caster casting from near
        /// the bot or an archer is not one (owner 2026-12-18: 127 of the first 1,113 escapes ran from casters and healers). Pure.
        /// </summary>
        public static bool FightsInMelee(bool attackOn, bool casting, bool rangedWeapon) => attackOn && !casting && !rangedWeapon;

        /// <summary>
        /// A caster uses Quickcast for a control spell (owner 2026-12-18): one with a cast time that an interruption would stop,
        /// when the bot has Quickcast ready and the power for twice the cost. Pure.
        /// </summary>
        public static bool UsesQuickCastForControl(bool hasCastTime, bool interrupted, bool uninterruptible, bool quickCastReady,
            bool powerForTwice) =>
            hasCastTime && interrupted && !uninterruptible && quickCastReady && powerForTwice;

        /// <summary>Whether a healer heals before or during an escape: the most hurt member of its group is in an emergency. Pure.</summary>
        public static bool HealsDuringEscape(int lowestGroupHealthPercent) =>
            lowestGroupHealthPercent < RvrFightMode.EmergencyHealBelowPercent;

        /// <summary>Whether the escapes so far in the window start a hold (the bot fights back instead). Pure.</summary>
        public static bool StartsEscapeHold(int escapesInWindow) => escapesInWindow >= RvrFightMode.EscapesBeforeHold;

        /// <summary>
        /// Owner 2026-12-19 ("un bot senza gruppo non deve scappare"): only a bot with at least one group-mate escapes from melee;
        /// a bot alone (no group, or the only member) fights by the ordinary rules - solo healers levelling in the frontier zones
        /// kept running from the monster they had pulled. Pure.
        /// </summary>
        public static bool EscapesFromMelee(int groupMemberCount) => groupMemberCount >= 2;

        /// <summary>The spot <see cref="RvrFightMode.EscapeAwayDistance"/> from the bot, straight away from the enemy. Pure.</summary>
        public static Vector2 AwayPoint(Vector2 bot, Vector2 enemy) =>
            bot + Away(bot, enemy) * RvrFightMode.EscapeAwayDistance;

        /// <summary>
        /// Owner 2026-12-18: the spot <paramref name="distance"/> from <paramref name="from"/>, away from the enemy and turned by <paramref name="turnDegrees"/>. Pure.
        /// </summary>
        public static Vector2 TurnedAwayPoint(Vector2 from, Vector2 enemy, double turnDegrees, float distance) =>
            from + Rotate(Away(from, enemy), turnDegrees) * distance;

        /// <summary>A random turn from a roll in [0, 1): between -<paramref name="maxTurnDegrees"/> and +<paramref name="maxTurnDegrees"/>. Pure.</summary>
        public static double EscapeTurn(double roll, double maxTurnDegrees) =>
            (2 * Math.Clamp(roll, 0, 1) - 1) * maxTurnDegrees;

        /// <summary>A random distance from a roll in [0, 1): between <paramref name="min"/> and <paramref name="max"/>. Pure.</summary>
        public static float EscapeDistance(double roll, int min, int max) =>
            (float)(min + Math.Clamp(roll, 0, 1) * (max - min));

        /// <summary>
        /// Whether an escaping bot sprints: more endurance than <see cref="RvrFightMode.EscapeSprintAboveEndurancePercent"/>, and
        /// a roll in [0, 1) below <see cref="RvrFightMode.EscapeSprintChancePercent"/> (owner 2026-12-19). Pure.
        /// </summary>
        public static bool SprintsOnEscape(int endurancePercent, double roll) =>
            endurancePercent > RvrFightMode.EscapeSprintAboveEndurancePercent && roll * 100 < RvrFightMode.EscapeSprintChancePercent;

        /// <summary>
        /// Owner 2026-12-18 ("mezz e root devono venire prima dello spostamento"): a caster spreads only while the enemy is still out
        /// of its control range (plus <see cref="RvrFightMode.IncSpreadRangeMargin"/>); within it, it casts first. Pure.
        /// </summary>
        public static bool SpreadsBeforeCastRange(float enemyDistance, int controlRange) =>
            enemyDistance > controlRange + RvrFightMode.IncSpreadRangeMargin;

        /// <summary>Owner 2026-12-18: the side a group member steps to at the start of an inc, alternating by its place in the group. Pure.</summary>
        public static int IncSpreadSide(int groupIndex) => groupIndex % 2 == 0 ? 1 : -1;

        /// <summary>
        /// Owner 2026-12-18: the spot <paramref name="distance"/> from <paramref name="me"/>, across the line from the enemy to the
        /// middle of the group, on <paramref name="side"/> (+1 or -1), so the group opens like a fan instead of standing in the
        /// enemy's line. Pure.
        /// </summary>
        public static Vector2 IncSpreadPoint(Vector2 me, Vector2 groupMiddle, Vector2 enemy, int side, float distance)
        {
            Vector2 line = Away(groupMiddle, enemy);
            Vector2 across = new(-line.Y, line.X);
            return me + across * (side >= 0 ? 1 : -1) * distance;
        }

        /// <summary>Behind the target: the back-style arc of StyleProcessor.CanUseStyle (angle from the target's front, degrees). Pure.</summary>
        public static bool InBackArc(double angle) => angle > 150 && angle < 210;

        /// <summary>Beside the target: the side-style arc of StyleProcessor.CanUseStyle. Pure.</summary>
        public static bool InSideArc(double angle) => angle >= 45 && angle <= 150 || angle >= 210 && angle <= 315;

        /// <summary>Owner 2026-12-19: the log name of a positional style's opening position (back, side, front). Pure.</summary>
        public static string PositionName(int openingRequirementValue) => openingRequirementValue switch
        {
            (int)DOL.GS.Styles.Style.eOpeningPosition.Back => "back",
            (int)DOL.GS.Styles.Style.eOpeningPosition.Side => "side",
            (int)DOL.GS.Styles.Style.eOpeningPosition.Front => "front",
            _ => "other",
        };

        /// <summary>In the target's front half. Pure.</summary>
        public static bool InFrontHalf(double angle) => angle < 90 || angle > 270;

        /// <summary>
        /// Owner 2026-12-19 ("l'uso degli stili posizionali può essere esteso anche al pve per bot e companion", "includerei anche
        /// i boss epici"): whom a melee attacker steps round. An enemy character only by the RvR rules ("rvr"); a monster, epic
        /// bosses and dragons included, for any autonomous bot or companion, in PvE and in the frontier alike ("pve"); else
        /// nobody (null). Pure.
        /// </summary>
        public static string FlankMode(bool fightsByRvrRules, bool autonomousOrCompanion, bool targetIsEnemyCharacter,
            bool targetIsMonster) =>
            targetIsEnemyCharacter ? (fightsByRvrRules ? "rvr" : null) : targetIsMonster && autonomousOrCompanion ? "pve" : null;

        /// <summary>
        /// Owner 2026-12-18: a melee attacker moves round its target when the target fights someone else and stands still, the
        /// attacker is in melee, and it has a back style and is not behind, or only a side style and is not beside. Pure.
        /// </summary>
        public static bool NeedsFlank(bool targetFightsSomeoneElse, bool targetMoving, bool inMelee, double angle, bool hasBackStyle,
            bool hasSideStyle)
        {
            if (!targetFightsSomeoneElse || targetMoving || !inMelee)
                return false;
            if (hasBackStyle)
                return !InBackArc(angle);
            return hasSideStyle && !InSideArc(angle);
        }

        /// <summary>
        /// Where to step, as an offset from the target's heading (4096 a turn): the back (2048), but from the target's front half
        /// first its near side (1024 or 3072), so the attacker walks round the target instead of through it; with only side styles,
        /// the near side. Pure.
        /// </summary>
        public static int FlankHeadingOffset(bool toBack, double angle)
        {
            int nearSide = angle < 180 ? 1024 : 3072;
            return toBack && !InFrontHalf(angle) ? 2048 : nearSide;
        }

        private static Vector2 Rotate(Vector2 vector, double degrees)
        {
            double radians = degrees * Math.PI / 180d;
            double cos = Math.Cos(radians), sin = Math.Sin(radians);
            return new((float)(vector.X * cos - vector.Y * sin), (float)(vector.X * sin + vector.Y * cos));
        }

        private static Vector2 Away(Vector2 from, Vector2 enemy)
        {
            Vector2 away = from - enemy;
            return away.LengthSquared() < 1e-6f ? Vector2.UnitX : Vector2.Normalize(away);
        }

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
