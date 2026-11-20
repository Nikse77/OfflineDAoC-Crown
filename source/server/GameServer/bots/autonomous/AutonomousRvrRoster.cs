using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-10-28: who joins an RvR warband or a battleground party. A party of eight wants one speed song, two who can
    /// heal, one who can mez or root and one tank; the rest are attackers. One bot can cover several of those (a Bard is speed
    /// and mez, a Shaman heals and roots). A Paladin does not count as a healer here. A smaller party drops its places in this
    /// order: attackers, tank, control, speed, healers. A party with a place left uncovered is still formed.
    /// </summary>
    public static class AutonomousRvrRoster
    {
        [Flags]
        public enum Role { None = 0, Speed = 1, Healer = 2, Control = 4, Tank = 8, Attacker = 16, Cleric = 32, Friar = 64 }

        public static bool IsSpeedClass(eCharacterClass characterClass) =>
            characterClass is eCharacterClass.Bard or eCharacterClass.Minstrel or eCharacterClass.Skald;

        /// <summary>Classes that heal in an RvR party: not the Paladin. Owner 2026-11-11: the Friar heals too (it was an attacker
        /// since 2026-10-28), so it can fill a healer place; Albion's roster keeps two Clerics for every Friar (the dashboard's
        /// BotCharacterGenerator rolls new bots that way).</summary>
        public static bool IsHealerClass(eCharacterClass characterClass) =>
            characterClass is eCharacterClass.Cleric or eCharacterClass.Friar or eCharacterClass.Druid or
                eCharacterClass.Warden or eCharacterClass.Healer or eCharacterClass.Shaman;

        /// <summary>Who mezzes or roots in a party. Albion: the Sorcerer and the Theurgist only (owner 2026-10-28); the other realms
        /// from the game's spell lines, the Bonedancer being an attacker only. Owner 2026-11-16: Hibernia is treated like Albion, so
        /// the Druid, the Bard and the Skald do not control (the Enchanter and the Mentalist do, as the Sorcerer and the Theurgist); in Midgard
        /// only the Runemaster and the Spiritmaster do, not the Healer and the Shaman. The launcher
        /// keeps the same lists when it rolls a new bot's class.</summary>
        public static bool IsControlClass(eCharacterClass characterClass) =>
            characterClass is eCharacterClass.Sorcerer or eCharacterClass.Theurgist or
                eCharacterClass.Spiritmaster or
                eCharacterClass.Runemaster or
                eCharacterClass.Enchanter or eCharacterClass.Mentalist;

        /// <summary>Who tanks in a party: the Paladin alone in Albion (owner 2026-10-28), the Warrior and the Thane in Midgard, the
        /// Hero and the Champion in Hibernia (and the Sluaghbinder). Not the PvE tank list of BotPartyRoles.</summary>
        public static bool IsTankClass(eCharacterClass characterClass) =>
            characterClass is eCharacterClass.Paladin or eCharacterClass.Warrior or eCharacterClass.Thane or
                eCharacterClass.Hero or eCharacterClass.Champion or eCharacterClass.Sluaghbinder;

        /// <summary>Owner 2026-11-16: the most Warriors a party takes as attackers (the one that tanks is not counted).</summary>
        public const int MaxFlexibleAttackers = 1;

        public static Role RolesOf(eCharacterClass characterClass)
        {
            Role roles = Role.None;
            if (IsSpeedClass(characterClass)) roles |= Role.Speed;
            if (IsHealerClass(characterClass)) roles |= Role.Healer;
            // The two healer classes of Albion and of Hibernia, told apart for the healer places (AlbionHealerPlan). Owner 2026-11-16:
            // the Druid is the Cleric of Hibernia (the main healer) and the Warden its Friar; the Bard is its Minstrel (speed only).
            if (characterClass is eCharacterClass.Cleric or eCharacterClass.Druid) roles |= Role.Cleric;
            if (characterClass is eCharacterClass.Friar or eCharacterClass.Warden) roles |= Role.Friar;
            if (IsControlClass(characterClass)) roles |= Role.Control;
            if (IsTankClass(characterClass)) roles |= Role.Tank;
            // Owner 2026-11-16: the Warrior tanks and attacks, so it counts as both.
            if (characterClass == eCharacterClass.Warrior) roles |= Role.Attacker;
            // Owner 2026-11-20: the Runemaster and the Spiritmaster, Midgard's control, control and attack: the one that takes the control place
            // is a control, the others are attackers with the Berserkers and the Savages (the party gets casters of damage as Albion's does).
            if (characterClass is eCharacterClass.Runemaster or eCharacterClass.Spiritmaster) roles |= Role.Attacker;
            // Whoever has no other role attacks.
            if (roles == Role.None) roles |= Role.Attacker;
            return roles;
        }

        public static Role RolesOf(GameBot bot) =>
            bot?.CharacterClass == null ? Role.None : RolesOf((eCharacterClass)bot.CharacterClass.ID);

        // The places of a party, kept in this order when it is small: the last of the list is dropped first (attackers
        // are not listed: they are what is left).
        private static readonly Role[] Places = [Role.Healer, Role.Healer, Role.Speed, Role.Control, Role.Tank];

        /// <summary>What a party of this size asks for: eight and up all five places, a smaller one the first of them.</summary>
        public static (Role Role, int Count)[] Requirements(int size) =>
            Places.Take(Math.Clamp(size, 0, Places.Length)).GroupBy(role => role)
                .Select(group => (group.Key, group.Count())).ToArray();

        /// <summary>
        /// Owner 2026-11-12: how the two healer places of an Albion party are filled. The leader counts. In this order of preference:
        /// Cleric + Friar, Cleric + Cleric, Friar + Friar, then a single Cleric, then a single Friar (the last two only when no second
        /// healer can be found). Returns how many Clerics and Friars to take from the pool, in the pool's own order. Pure.
        /// </summary>
        public static (int Clerics, int Friars) AlbionHealerPlan(bool leaderIsCleric, bool leaderIsFriar,
            int availableClerics, int availableFriars, int healerPlaces, int slots)
        {
            if (slots <= 0 || healerPlaces <= 0) return (0, 0);
            int haveClerics = leaderIsCleric ? 1 : 0, haveFriars = leaderIsFriar ? 1 : 0;
            (int Clerics, int Friars)[] wanted = healerPlaces >= 2
                ? [(1, 1), (2, 0), (0, 2), (1, 0), (0, 1)]
                : [(1, 0), (0, 1)];
            foreach ((int clerics, int friars) in wanted)
            {
                int takeClerics = clerics - haveClerics, takeFriars = friars - haveFriars;
                if (takeClerics < 0 || takeFriars < 0 || takeClerics > availableClerics || takeFriars > availableFriars ||
                    takeClerics + takeFriars > slots) continue;
                return (takeClerics, takeFriars);
            }

            return (0, 0);
        }

        /// <summary>
        /// Picks <paramref name="count"/> members from the pool (already in the order the caller prefers: level, then
        /// distance) to go with the leader: first whoever covers a place the party still lacks (most places at once first), then
        /// attackers, then the rest. A place nobody in the pool can cover stays uncovered.
        /// </summary>
        public static int[] Select(Role leader, IReadOnlyList<Role> pool, int count)
        {
            count = Math.Min(count, pool.Count);
            var chosen = new List<int>();
            if (count <= 0) return [];
            var needs = Requirements(count + 1);

            // The healer places first, by the Cleric and Friar flags (Cleric and Friar in Albion, Druid and Warden in Hibernia);
            // Midgard's pool has neither, gives (0, 0) and nothing happens.
            int healerPlaces = needs.Where(need => need.Role == Role.Healer).Sum(need => need.Count);
            int healerSlots = Math.Min(healerPlaces - (leader.HasFlag(Role.Healer) ? 1 : 0), count);
            if (healerSlots > 0)
            {
                int[] clerics = Enumerable.Range(0, pool.Count).Where(index => pool[index].HasFlag(Role.Cleric)).ToArray();
                int[] friars = Enumerable.Range(0, pool.Count).Where(index => pool[index].HasFlag(Role.Friar)).ToArray();
                (int takeClerics, int takeFriars) = AlbionHealerPlan(leader.HasFlag(Role.Cleric), leader.HasFlag(Role.Friar),
                    clerics.Length, friars.Length, healerPlaces, healerSlots);
                chosen.AddRange(clerics.Take(takeClerics));
                chosen.AddRange(friars.Take(takeFriars));
            }

            int Have(Role role) => (leader.HasFlag(role) ? 1 : 0) + chosen.Count(index => pool[index].HasFlag(role));
            List<Role> Missing() => needs.Where(need => Have(need.Role) < need.Count).Select(need => need.Role).ToList();

            while (chosen.Count < count)
            {
                List<Role> missing = Missing();
                if (missing.Count == 0) break;
                int best = -1, bestScore = 0;
                for (int index = 0; index < pool.Count; index++)
                {
                    if (chosen.Contains(index)) continue;
                    // Owner 2026-11-16: at equal score the one that does only what the place asks goes first, so the tank place takes a
                    // Thane when there is one and a Warrior only when there is not (the Warrior can attack, and is left for that).
                    int score = missing.Count(role => pool[index].HasFlag(role)) * 2 +
                                (pool[index].HasFlag(Role.Tank) && pool[index].HasFlag(Role.Attacker) ? 0 : 1);
                    if (score > 1 && score > bestScore) { best = index; bestScore = score; }
                }
                if (best < 0) break;
                chosen.Add(best);
            }

            // The rest: attackers up to their share of the party, then whoever is nearest in the caller's order, then the attackers
            // that are left. Owner 2026-11-16: without the share the first parties took every attacker (four each) and the last
            // eight of thirty-four Hibernian parties were left with none (Bards, Druids, Wardens, Enchanters, Mentalists and a tank).
            // The share is the attackers' proportion of the free bots (the pool and the leader): when attackers are plenty a party
            // takes them as before, when they are few each party takes only its part and the next one still finds some.
            int poolAttackers = (leader.HasFlag(Role.Attacker) ? 1 : 0) + pool.Count(role => role.HasFlag(Role.Attacker));
            int attackerShare = (int)Math.Ceiling((count + 1) * poolAttackers / (double)(pool.Count + 1));
            // A Warrior picked for the tank place does not count as an attacker (a second Warrior can be the attacker: owner 2026-11-16).
            bool AttacksOnly(Role role) => role.HasFlag(Role.Attacker) && !role.HasFlag(Role.Tank);
            int attackers = (AttacksOnly(leader) ? 1 : 0) + chosen.Count(index => AttacksOnly(pool[index]));
            int[] rest = Enumerable.Range(0, pool.Count).Where(index => !chosen.Contains(index)).ToArray();
            // Owner 2026-11-16: at most one Warrior (a tank that can attack) attacks in a party, besides the one that tanks.
            int flexibleAttackers = 0;
            bool Flexible(Role role) => role.HasFlag(Role.Tank) && role.HasFlag(Role.Attacker);
            bool MayAttack(int index) => !Flexible(pool[index]) || flexibleAttackers < MaxFlexibleAttackers;
            foreach (int index in rest.Where(index => pool[index].HasFlag(Role.Attacker)))
            {
                if (chosen.Count >= count || attackers >= attackerShare) break;
                if (!MayAttack(index)) continue;
                chosen.Add(index);
                attackers++;
                if (Flexible(pool[index])) flexibleAttackers++;
            }
            foreach (int index in rest.Where(index => !chosen.Contains(index) && !pool[index].HasFlag(Role.Attacker)))
            {
                if (chosen.Count >= count) break;
                chosen.Add(index);
            }
            foreach (int index in rest.Where(index => !chosen.Contains(index)))
            {
                if (chosen.Count >= count) break;
                if (!MayAttack(index)) continue;
                chosen.Add(index);
                if (Flexible(pool[index])) flexibleAttackers++;
            }
            return chosen.ToArray();
        }

        /// <summary>For the log: how many of each role a party has.</summary>
        public static string Summary(IEnumerable<Role> members)
        {
            Role[] all = members.ToArray();
            return $"speed={all.Count(role => role.HasFlag(Role.Speed))} healers={all.Count(role => role.HasFlag(Role.Healer))} " +
                   $"control={all.Count(role => role.HasFlag(Role.Control))} tanks={all.Count(role => role.HasFlag(Role.Tank))} " +
                   $"attackers={all.Count(role => role.HasFlag(Role.Attacker))} " +
                   $"clerics={all.Count(role => role.HasFlag(Role.Cleric))} friars={all.Count(role => role.HasFlag(Role.Friar))}";
        }
    }
}
