using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-15: the class rules for a fight against an epic boss (any GameEpicBoss: the dragons, King Barfog, the Darkness
    /// Falls lords...), kept apart from the ordinary combat rules. The bot's brain asks this module at a few fixed points (its aggro
    /// turn, its heal choice, its heal reservation, the raid's engage); when the module has nothing to say, the ordinary rules apply,
    /// and outside an epic boss fight nothing changes. The places around the boss and the mana thrift are in BossFightMode.
    /// <list type="bullet">
    /// <item>Casters and healers (BossFightMode.KeepsDistance) never fight in melee, with no exception (out of power, hit in melee).</item>
    /// <item>One of them nearer the boss than <see cref="StepBackBelow"/> steps back to <see cref="StepBackTo"/> when it is not casting.</item>
    /// <item>They walk to their place around the boss also while they fight.</item>
    /// <item>The main healers (Cleric, Healer, Druid) cast no attack spell, heal the tanks first and then the others, choose the smallest
    /// heal that covers the wound, and reserve their patient so that two healers do not heal the same wound.</item>
    /// </list>
    /// </summary>
    public static class BossFightTactics
    {
        /// <summary>A caster or healer nearer the boss than this steps back...</summary>
        public const int StepBackBelow = 500;
        /// <summary>...to this distance from the boss, straight away from it.</summary>
        public const int StepBackTo = 800;
        /// <summary>At most one step back per bot in this time.</summary>
        public const long StepBackIntervalMilliseconds = 3_000;
        /// <summary>A step back is walked for at most this long before the bot fights again.</summary>
        public const long StepBackWalkMilliseconds = 6_000;
        /// <summary>A bot's BOSS_FIGHT_STEP_BACK line at most this often.</summary>
        public const long StepBackLogIntervalMilliseconds = 30_000;
        /// <summary>
        /// Owner 2026-12-15: a healer walking to its place stops to heal a member of its group (or itself) below this, the emergency of
        /// the ordinary heals; otherwise it walks on.
        /// </summary>
        public const int HealOnTheWayBelowPercent = 40;
        /// <summary>A group heal only when at least this many members of the healer's group need healing.</summary>
        public const int GroupHealMinimumPatients = 3;

        /// <summary>The main healers: the classes whose job in a group is healing.</summary>
        public static bool IsMainHealer(eCharacterClass characterClass) =>
            characterClass is eCharacterClass.Cleric or eCharacterClass.Healer or eCharacterClass.Druid;

        /// <summary>Whether a melee attack is refused: a caster or healer in an epic boss fight never swings a weapon. Pure.</summary>
        public static bool RefusesMelee(bool bossFight, bool keepsDistance, bool distanceWeapon) =>
            bossFight && keepsDistance && !distanceWeapon;

        /// <summary>Whether a healer walking to its place stops to heal: the most hurt of its group is in an emergency. Pure.</summary>
        public static bool HealsOnTheWay(int lowestGroupHealthPercent) => lowestGroupHealthPercent < HealOnTheWayBelowPercent;

        /// <summary>Whether a caster or healer steps back: too near the boss and not casting. Pure.</summary>
        public static bool NeedsStepBack(float distanceToBoss, bool casting) => !casting && distanceToBoss < StepBackBelow;

        /// <summary>The point <see cref="StepBackTo"/> from the boss, on the line from the boss through the bot. Pure.</summary>
        public static Vector2 StepBackPoint(Vector2 boss, Vector2 bot)
        {
            Vector2 away = bot - boss;
            away = away.LengthSquared() < 1e-6f ? Vector2.UnitX : Vector2.Normalize(away);
            return boss + away * StepBackTo;
        }

        /// <summary>
        /// The patient a main healer prefers: a tank before anybody else, then the lower health; <paramref name="hasCurrent"/> false: there
        /// is no patient yet. Pure.
        /// </summary>
        public static bool PrefersPatient(bool candidateTank, int candidateHealthPercent, bool hasCurrent, bool currentTank, int currentHealthPercent)
        {
            if (!hasCurrent)
                return true;
            if (candidateTank != currentTank)
                return candidateTank;
            return candidateHealthPercent < currentHealthPercent;
        }

        /// <summary>
        /// The heal that spends the least: among the heals the healer may cast now (their healing amounts and power costs), the smallest one
        /// that covers the whole wound (at equal heal the cheaper); when none covers it, the biggest. -1 when none may be cast. Pure.
        /// </summary>
        public static int ChooseHeal(IReadOnlyList<double> amounts, IReadOnlyList<int> costs, double wound)
        {
            int best = -1;
            for (int i = 0; i < amounts.Count; i++)
            {
                if (best < 0)
                {
                    best = i;
                    continue;
                }
                bool covers = amounts[i] >= wound, bestCovers = amounts[best] >= wound;
                if (covers != bestCovers)
                {
                    if (covers)
                        best = i;
                    continue;
                }
                if (covers ? amounts[i] < amounts[best] || amounts[i] == amounts[best] && costs[i] < costs[best]
                           : amounts[i] > amounts[best] || amounts[i] == amounts[best] && costs[i] < costs[best])
                    best = i;
            }
            return best;
        }

        /// <summary>Whether a group heal is worth its mana: enough members of the healer's group need healing. Pure.</summary>
        public static bool GroupHealWorthIt(int groupPatients) => groupPatients >= GroupHealMinimumPatients;

        /// <summary>
        /// The order of the shared heal reservation in an epic boss fight: a tank below the threshold first, then the lower projected
        /// health. Lower is better. Pure.
        /// </summary>
        public static (int, double) ReservationRank(bool tank, double projectedHealthPercent) => (tank ? 0 : 1, projectedHealthPercent);

        /// <summary>The heals a healer cast in a boss fight, by kind, between two BOSS_FIGHT_HEAL lines.</summary>
        public sealed class HealCounts
        {
            public int Instant, Big, Efficient, Group, OverTime, OnTanks, CoveredSkipped;

            public void Clear() => Instant = Big = Efficient = Group = OverTime = OnTanks = CoveredSkipped = 0;
        }
    }
}
