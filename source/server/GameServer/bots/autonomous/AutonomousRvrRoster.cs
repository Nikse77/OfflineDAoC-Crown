using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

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
        public enum Role { None = 0, Speed = 1, Healer = 2, Control = 4, Tank = 8, Attacker = 16, MainHealer = 32, SecondHealer = 64, Mender = 128, Melee = 512, Caster = 1024, AugMender = 2048, Stealth = 4096 }

        public static bool IsSpeedClass(eCharacterClass characterClass) =>
            characterClass is eCharacterClass.Bard or eCharacterClass.Minstrel or eCharacterClass.Skald;

        /// <summary>Classes that heal in an RvR party: not the Paladin. Owner 2026-11-11: the Friar heals too (it was an attacker
        /// since 2026-10-28), so it can fill a healer place; Albion's roster keeps two Clerics for every Friar (the dashboard's
        /// BotCharacterGenerator rolls new bots that way). Owner 2026-11-22: the Shaman is a controller only, not a healer.</summary>
        public static bool IsHealerClass(eCharacterClass characterClass) =>
            characterClass is eCharacterClass.Cleric or eCharacterClass.Friar or eCharacterClass.Druid or
                eCharacterClass.Warden or eCharacterClass.Healer;

        /// <summary>Who mezzes or roots in a party. Albion: the Sorcerer and the Theurgist only (owner 2026-10-28); the other realms
        /// from the game's spell lines, the Bonedancer being an attacker only. Owner 2026-11-16: Hibernia is treated like Albion, so
        /// the Druid, the Bard and the Skald do not control (the Enchanter and the Mentalist do, as the Sorcerer and the Theurgist); in Midgard
        /// the Spiritmaster and the Shaman control (owner 2026-11-22: the Runemaster is an attacker only). The launcher
        /// keeps the same lists when it rolls a new bot's class.</summary>
        public static bool IsControlClass(eCharacterClass characterClass) =>
            characterClass is eCharacterClass.Sorcerer or eCharacterClass.Theurgist or
                eCharacterClass.Spiritmaster or eCharacterClass.Shaman or
                eCharacterClass.Enchanter or eCharacterClass.Mentalist;

        /// <summary>Who tanks in a party: the Paladin alone in Albion (owner 2026-10-28), the Warrior and the Thane in Midgard, the
        /// Hero and the Champion in Hibernia (and the Sluaghbinder). Not the PvE tank list of BotPartyRoles.</summary>
        public static bool IsTankClass(eCharacterClass characterClass) =>
            characterClass is eCharacterClass.Paladin or eCharacterClass.Warrior or eCharacterClass.Thane or
                eCharacterClass.Hero or eCharacterClass.Champion or eCharacterClass.Sluaghbinder;

        /// <summary>Owner 2026-11-16: the most Warriors a party takes as attackers (the one that tanks is not counted).</summary>
        public const int MaxFlexibleAttackers = 1;

        /// <summary>Owner 2026-11-21: of the three attacker places of a party, one is a caster and two are melee.</summary>
        public const int WantedCasters = 1, WantedMelee = 2;

        public static Role RolesOf(eCharacterClass characterClass)
        {
            Role roles = Role.None;
            if (IsSpeedClass(characterClass)) roles |= Role.Speed;
            if (IsHealerClass(characterClass)) roles |= Role.Healer;
            // Owner 2026-11-22: the two healer places are a main healer and a second healer (RealmHealerPlan). The Cleric and the
            // Druid are the main healer; the Friar and the Warden are the second healer. The names are realm-neutral.
            if (characterClass is eCharacterClass.Cleric or eCharacterClass.Druid) roles |= Role.MainHealer;
            if (characterClass is eCharacterClass.Friar or eCharacterClass.Warden) roles |= Role.SecondHealer;
            if (IsControlClass(characterClass)) roles |= Role.Control;
            if (IsTankClass(characterClass)) roles |= Role.Tank;
            // Owner 2026-11-16: the Warrior tanks and attacks, so it counts as both.
            if (characterClass == eCharacterClass.Warrior) roles |= Role.Attacker;
            // Owner 2026-11-22: the Spiritmaster and the Shaman are controllers only, never attackers or healers; the Runemaster
            // is an attacker only.
            if (characterClass == eCharacterClass.Healer) roles |= Role.Mender;
            // Whoever has no other role attacks.
            if (roles == Role.None) roles |= Role.Attacker;
            // Owner 2026-11-22: a stealth class (the Minstrel excluded) attacks and can fill one attacker place in a group, last and
            // only when no other member can fill it (AutonomousRvrFormation.MaxStealthPerGroup, AutonomousRvrRoster.Select).
            if (AutonomousRvrFormation.IsSoloStealth(characterClass)) roles |= Role.Stealth | Role.Attacker;
            // Owner 2026-11-21: how an attacker fights, for the three attacker places of a party (two melee, one caster). The stealth
            // classes have neither: they go alone and are not in the pool of a party (AutonomousRvrFormation.IsSoloStealth).
            if (characterClass is eCharacterClass.Armsman or eCharacterClass.Mercenary or eCharacterClass.Reaver or
                eCharacterClass.Warrior or eCharacterClass.Berserker or eCharacterClass.Savage or eCharacterClass.Blademaster or
                eCharacterClass.Valewalker or eCharacterClass.Thane or eCharacterClass.Hero or eCharacterClass.Champion or
                eCharacterClass.Paladin) roles |= Role.Melee;
            if (characterClass is eCharacterClass.Wizard or eCharacterClass.Cabalist or eCharacterClass.Necromancer or
                eCharacterClass.Runemaster or eCharacterClass.Bonedancer or eCharacterClass.Spiritmaster or
                eCharacterClass.Shaman or eCharacterClass.Theurgist or eCharacterClass.Sorcerer or
                eCharacterClass.Enchanter or eCharacterClass.Mentalist or eCharacterClass.Eldritch or
                eCharacterClass.Animist) roles |= Role.Caster;
            return roles;
        }

        public static Role RolesOf(GameBot bot)
        {
            if (bot?.CharacterClass == null) return Role.None;
            Role roles = RolesOf((eCharacterClass)bot.CharacterClass.ID);
            if (bot.BotSpec?.SpecType == eSpecType.AugHealer) roles |= Role.AugMender;
            return roles;
        }

        // The places of a party, kept in this order when it is small: the last of the list is dropped first (attackers
        // are not listed: they are what is left). Owner 2026-11-22: a Midgard party of eight asks for a second control
        // (the Shaman and the Spiritmaster) and has two attacker places, one caster and one melee; Albion and Hibernia
        // keep one control and three attacker places.
        private static readonly Role[] Places = [Role.Healer, Role.Healer, Role.Speed, Role.Control, Role.Tank];
        private static Role[] PlacesFor(eRealm realm, int size) =>
            realm == eRealm.Midgard && size >= 8
                ? [Role.Healer, Role.Healer, Role.Speed, Role.Control, Role.Control, Role.Tank]
                : Places;

        /// <summary>What a party of this size asks for: eight and up all the places, a smaller one the first of them.</summary>
        public static (Role Role, int Count)[] Requirements(int size, eRealm realm = eRealm.Albion)
        {
            Role[] places = PlacesFor(realm, size);
            return places.Take(Math.Clamp(size, 0, places.Length)).GroupBy(role => role)
                .Select(group => (group.Key, group.Count())).ToArray();
        }

        /// <summary>Owner 2026-11-27: whether a party still has a place for the candidate's role. The caps are the
        /// RvR ones (two healers, one speed, the realm's controllers, one tank, the remaining attacker places, and
        /// at most one flexible Warrior attacker besides the tank) and a party that reaches eight must also pass
        /// <see cref="HasRequiredRoles"/>. Pure.</summary>
        public static bool CanJoin(IReadOnlyList<Role> current, Role candidate, eRealm realm = eRealm.Albion)
        {
            if (current == null || current.Count >= 8)
                return false;
            Role[] final = current.Append(candidate).ToArray();
            if (final.Length == 8 && !HasRequiredRoles(final, realm))
                return false;
            int maxControl = realm == eRealm.Midgard ? 2 : 1;
            int maxFighters = realm == eRealm.Midgard ? 3 : 4;
            int healers = current.Count(role => role.HasFlag(Role.Healer));
            int speed = current.Count(role => role.HasFlag(Role.Speed));
            int control = current.Count(role => role.HasFlag(Role.Control));
            int fighters = current.Count(role => role.HasFlag(Role.Attacker) || role.HasFlag(Role.Tank));
            bool tankPlace = candidate.HasFlag(Role.Tank) && !current.Any(role => role.HasFlag(Role.Tank));
            bool attackerPlace = candidate.HasFlag(Role.Attacker) && fighters < maxFighters;
            // A Warrior (tank and attacker) may attack only once besides the member that tanks: the other
            // attackers are the plain ones. A non-flexible tank (Paladin, Hero, ...) leaves the flexible place free.
            // The melee/caster split of Select stays a preference: enforcing it here would leave a party below
            // eight when the pool has no caster, which is not a role-compatibility failure.
            if (attackerPlace && !tankPlace && candidate.HasFlag(Role.Tank) && candidate.HasFlag(Role.Attacker))
            {
                int flexible = current.Count(role => role.HasFlag(Role.Tank) && role.HasFlag(Role.Attacker));
                int steadyTanks = current.Count(role => role.HasFlag(Role.Tank) && !role.HasFlag(Role.Attacker));
                int flexibleTank = steadyTanks > 0 ? 0 : Math.Min(1, flexible);
                if (flexible - flexibleTank >= MaxFlexibleAttackers)
                    attackerPlace = false;
            }
            return (candidate.HasFlag(Role.Healer) && healers < 2) ||
                   (candidate.HasFlag(Role.Speed) && speed < 1) ||
                   (candidate.HasFlag(Role.Control) && control < maxControl) ||
                   tankPlace ||
                   attackerPlace;
        }

        /// <summary>
        /// Owner 2026-11-22: how the two healer places of an Albion or Hibernia party are filled. The leader counts. In this order
        /// of preference: Main + Second, Main + Main, Second + Second, then a single Main, then a single Second (the last two only
        /// when no second healer can be found). Returns how many main and second healers to take from the pool, in the pool's own
        /// order. Pure.
        /// </summary>
        public static (int Main, int Second) RealmHealerPlan(bool leaderIsMain, bool leaderIsSecond,
            int availableMain, int availableSecond, int healerPlaces, int slots)
        {
            if (slots <= 0 || healerPlaces <= 0) return (0, 0);
            int haveMain = leaderIsMain ? 1 : 0, haveSecond = leaderIsSecond ? 1 : 0;
            (int Main, int Second)[] wanted = healerPlaces >= 2
                ? [(1, 1), (2, 0), (0, 2), (1, 0), (0, 1)]
                : [(1, 0), (0, 1)];
            foreach ((int main, int second) in wanted)
            {
                int takeMain = main - haveMain, takeSecond = second - haveSecond;
                if (takeMain < 0 || takeSecond < 0 || takeMain > availableMain || takeSecond > availableSecond ||
                    takeMain + takeSecond > slots) continue;
                return (takeMain, takeSecond);
            }

            return (0, 0);
        }

        /// <summary>
        /// Owner 2026-11-22: the two healer places of a Midgard party are two Healers, one Mending and one Aug. The Shaman is a
        /// controller only and never fills a healer place. When the Healers are scarce the party saves them for the parties still to
        /// form and takes two of one kind, or one, before leaving the place uncovered. The leader counts. Returns how many Mending
        /// and Aug Healers to take from the pool. Pure.
        /// </summary>
        public static (int Mending, int Aug) MidgardHealerPlan(bool leaderIsMending, bool leaderIsAug,
            int availableMending, int availableAug, int healerPlaces, int slots, int partiesLeft)
        {
            if (slots <= 0 || healerPlaces <= 0) return (0, 0);
            int haveMending = leaderIsMending ? 1 : 0, haveAug = leaderIsAug ? 1 : 0;
            bool secondHealer = availableMending + availableAug + haveMending + haveAug > partiesLeft;
            (int Mending, int Aug)[] wanted = healerPlaces >= 2
                ? secondHealer
                    ? [(1, 1), (2, 0), (0, 2), (1, 0), (0, 1)]
                    : [(1, 0), (0, 1), (2, 0), (0, 2)]
                : [(1, 0), (0, 1)];
            foreach ((int mending, int aug) in wanted)
            {
                int takeMending = mending - haveMending, takeAug = aug - haveAug;
                if (takeMending < 0 || takeAug < 0 || takeMending > availableMending || takeAug > availableAug ||
                    takeMending + takeAug > slots) continue;
                return (takeMending, takeAug);
            }

            return (0, 0);
        }

        /// <summary>
        /// Picks <paramref name="count"/> members from the pool (already in the order the caller prefers: level, then
        /// distance) to go with the leader: first whoever covers a place the party still lacks (most places at once first), then
        /// attackers, then the rest. A place nobody in the pool can cover stays uncovered.
        /// </summary>
        public static int[] Select(Role leader, IReadOnlyList<Role> pool, int count, eRealm realm = eRealm.Albion)
        {
            count = Math.Min(count, pool.Count);
            var chosen = new List<int>();
            if (count <= 0) return [];
            var needs = Requirements(count + 1, realm);
            int attackerPlaces = Math.Max(0, count + 1 - PlacesFor(realm, count + 1).Length);
            int wantedCasters = Math.Min(WantedCasters, attackerPlaces);
            int wantedMelee = attackerPlaces - wantedCasters;

            // The healer places first, by the Cleric and Friar flags (Cleric and Friar in Albion, Druid and Warden in Hibernia), then
            // by Midgard's Mending and Aug Healers and its Shaman fallback (owner 2026-11-22).
            int healerPlaces = needs.Where(need => need.Role == Role.Healer).Sum(need => need.Count);
            int healerSlots = Math.Min(healerPlaces - (leader.HasFlag(Role.Healer) ? 1 : 0), count);
            if (healerSlots > 0)
            {
                int[] mains = Enumerable.Range(0, pool.Count).Where(index => pool[index].HasFlag(Role.MainHealer)).ToArray();
                int[] seconds = Enumerable.Range(0, pool.Count).Where(index => pool[index].HasFlag(Role.SecondHealer)).ToArray();
                (int takeMain, int takeSecond) = RealmHealerPlan(leader.HasFlag(Role.MainHealer), leader.HasFlag(Role.SecondHealer),
                    mains.Length, seconds.Length, healerPlaces, healerSlots);
                chosen.AddRange(mains.Take(takeMain));
                chosen.AddRange(seconds.Take(takeSecond));
                int[] augMenders = Enumerable.Range(0, pool.Count).Where(index => pool[index].HasFlag(Role.AugMender)).ToArray();
                int[] menders = Enumerable.Range(0, pool.Count).Where(index => pool[index].HasFlag(Role.Mender)).ToArray();
                int[] mendingMenders = menders.Where(index => !augMenders.Contains(index)).ToArray();
                (int takeMending, int takeAug) = MidgardHealerPlan(
                    leader.HasFlag(Role.Mender) && !leader.HasFlag(Role.AugMender), leader.HasFlag(Role.AugMender),
                    mendingMenders.Length, augMenders.Length, healerPlaces, healerSlots, PartiesLeft(pool.Count, count));
                chosen.AddRange(mendingMenders.Take(takeMending));
                chosen.AddRange(augMenders.Take(takeAug));
            }

            int Have(Role role) => (leader.HasFlag(role) ? 1 : 0) + chosen.Count(index => pool[index].HasFlag(role));
            List<Role> Missing() => needs.Where(need => Have(need.Role) < need.Count).Select(need => need.Role).ToList();
            // Owner 2026-11-23: one speed at most, two healers at most, and the realm's controller maximum (one in Albion and
            // Hibernia, two in Midgard). The minima (one of each) are checked before a group is formed (HasRequiredRoles).
            int maxControl = realm == eRealm.Midgard ? 2 : 1;
            // Owner 2026-11-23: attackers and tanks together are at most four in Albion and Hibernia, three in Midgard (and at
            // least two: HasRequiredRoles). A Warrior, tank and attacker, counts once.
            int maxFighters = realm == eRealm.Midgard ? 3 : 4;
            bool Fights(Role role) => role.HasFlag(Role.Attacker) || role.HasFlag(Role.Tank);
            int Fighters() => (Fights(leader) ? 1 : 0) + chosen.Count(index => Fights(pool[index]));
            bool WithinCaps(Role role) =>
                (!role.HasFlag(Role.Speed) || Have(Role.Speed) < 1) &&
                (!role.HasFlag(Role.Healer) || Have(Role.Healer) < 2) &&
                (!role.HasFlag(Role.Control) || Have(Role.Control) < maxControl) &&
                (!Fights(role) || Fighters() < maxFighters);

            while (chosen.Count < count)
            {
                List<Role> missing = Missing();
                if (missing.Count == 0) break;
                int best = -1, bestScore = 0;
                for (int index = 0; index < pool.Count; index++)
                {
                    if (chosen.Contains(index) || !WithinCaps(pool[index])) continue;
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
            bool IsStealth(int index) => pool[index].HasFlag(Role.Stealth);
            int stealthPicked = leader.HasFlag(Role.Stealth) ? 1 : 0;
            bool MayAttack(int index) => (!Flexible(pool[index]) || flexibleAttackers < MaxFlexibleAttackers) &&
                !(IsStealth(index) && stealthPicked >= AutonomousRvrFormation.MaxStealthPerGroup);
            // Owner 2026-11-21: the three attacker places of a party are two melee and one caster. The attackers beyond the fixed places
            // (a Spiritmaster that takes the control place is not one) are counted by type; a missing caster, then the missing melee, are
            // taken first. The attackers that follow are not of a type already full, and those the parties still to form need (a caster
            // and a melee each) are left for last, so the last parties still find them.
            bool OfType(int index, Role type) => pool[index].HasFlag(Role.Attacker) && pool[index].HasFlag(type);
            int haveCasters = 0, haveMelee = 0;
            var beyondPlaces = new List<Role> { leader };
            beyondPlaces.AddRange(chosen.Select(index => pool[index]));
            foreach (Role place in PlacesFor(realm, count + 1))
            {
                int fewest = -1;
                for (int i = 0; i < beyondPlaces.Count; i++)
                    if (beyondPlaces[i].HasFlag(place) && (fewest < 0 ||
                        BitOperations.PopCount((uint)beyondPlaces[i]) < BitOperations.PopCount((uint)beyondPlaces[fewest]))) fewest = i;
                if (fewest >= 0) beyondPlaces.RemoveAt(fewest);
            }
            haveCasters = beyondPlaces.Count(role => role.HasFlag(Role.Attacker) && role.HasFlag(Role.Caster));
            haveMelee = beyondPlaces.Count(role => role.HasFlag(Role.Attacker) && role.HasFlag(Role.Melee));
            foreach (Role type in new[] { Role.Caster, Role.Melee, Role.Melee })
            {
                if (Fighters() >= maxFighters) break;
                if ((type == Role.Caster ? haveCasters : haveMelee) >= (type == Role.Caster ? wantedCasters : wantedMelee)) continue;
                foreach (int index in rest)
                {
                    if (chosen.Count >= count) break;
                    if (chosen.Contains(index) || !OfType(index, type) || !MayAttack(index)) continue;
                    chosen.Add(index);
                    attackers++;
                    if (Flexible(pool[index])) flexibleAttackers++;
                    if (type == Role.Caster) haveCasters++; else haveMelee++;
                    break;
                }
            }

            int partiesLeft = PartiesLeft(pool.Count, count);
            int Left(Role type) => Enumerable.Range(0, pool.Count).Count(i => !chosen.Contains(i) && OfType(i, type));
            bool Reserved(int index) => OfType(index, Role.Caster) && Left(Role.Caster) - 1 < partiesLeft - 1 ||
                                        OfType(index, Role.Melee) && Left(Role.Melee) - 1 < partiesLeft - 1;
            int[] attackerOrder = rest.Where(index => pool[index].HasFlag(Role.Attacker)).ToArray();
            attackerOrder = attackerOrder.Where(index => !Reserved(index)).Concat(attackerOrder.Where(Reserved)).ToArray();
            // Owner 2026-11-22: the stealth classes go after every other attacker, the reserved ones included: only when none is
            // left can one of them fill the last attacker place.
            attackerOrder = attackerOrder.Where(index => !IsStealth(index)).Concat(attackerOrder.Where(IsStealth)).ToArray();
            foreach (int index in attackerOrder)
            {
                if (chosen.Count >= count || attackers >= attackerShare || Fighters() >= maxFighters) break;
                if (chosen.Contains(index) || !MayAttack(index)) continue;
                if (OfType(index, Role.Caster) && haveCasters >= wantedCasters || OfType(index, Role.Melee) && haveMelee >= wantedMelee) continue;
                chosen.Add(index);
                attackers++;
                if (OfType(index, Role.Caster)) haveCasters++;
                if (OfType(index, Role.Melee)) haveMelee++;
                if (Flexible(pool[index])) flexibleAttackers++;
                if (IsStealth(index)) stealthPicked++;
            }
            // Owner 2026-11-22: a tank class (Paladin, Thane, Hero, Champion, Sluaghbinder) never takes a free control or speed
            // place: while one of those places is missing it is skipped. The other members fill the remaining seats, as before.
            foreach (int index in rest.Where(index => !chosen.Contains(index) && !pool[index].HasFlag(Role.Attacker)))
            {
                if (chosen.Count >= count) break;
                if (!WithinCaps(pool[index])) continue;
                if (pool[index].HasFlag(Role.Tank) && Missing().Any(role => role is Role.Control or Role.Speed)) continue;
                chosen.Add(index);
            }
            foreach (int index in rest.Where(index => !chosen.Contains(index) && pool[index].HasFlag(Role.Attacker)))
            {
                if (chosen.Count >= count || attackers >= attackerShare || Fighters() >= maxFighters) break;
                if (!MayAttack(index)) continue;
                chosen.Add(index);
                attackers++;
                if (Flexible(pool[index])) flexibleAttackers++;
                if (IsStealth(index)) stealthPicked++;
            }
            return chosen.ToArray();
        }

        /// <summary>Owner 2026-11-23: a party is formed only with one speed, at least one healer (at most two), at least one
        /// controller (at most one in Albion and Hibernia, two in Midgard) and at least two attackers and tanks together (at most
        /// four in Albion and Hibernia, three in Midgard). A Warrior counts once.</summary>
        public static bool HasRequiredRoles(IEnumerable<Role> members, eRealm realm)
        {
            Role[] all = members.ToArray();
            int speed = all.Count(role => role.HasFlag(Role.Speed));
            int healers = all.Count(role => role.HasFlag(Role.Healer));
            int control = all.Count(role => role.HasFlag(Role.Control));
            int maxControl = realm == eRealm.Midgard ? 2 : 1;
            int maxFighters = realm == eRealm.Midgard ? 3 : 4;
            int fighters = all.Count(role => role.HasFlag(Role.Attacker) || role.HasFlag(Role.Tank));
            return speed >= 1 && speed <= 1 && healers >= 1 && healers <= 2 &&
                   control >= 1 && control <= maxControl && fighters >= 2 && fighters <= maxFighters;
        }

        /// <summary>How many parties of this size the free bots (the pool and the leader) still make.</summary>
        private static int PartiesLeft(int poolSize, int count) => (int)Math.Ceiling((poolSize + 1) / (double)(count + 1));

        /// <summary>For the log: how many of each role a party has.</summary>
        public static string Summary(IEnumerable<Role> members)
        {
            Role[] all = members.ToArray();
            return $"speed={all.Count(role => role.HasFlag(Role.Speed))} healers={all.Count(role => role.HasFlag(Role.Healer))} " +
                   $"control={all.Count(role => role.HasFlag(Role.Control))} tanks={all.Count(role => role.HasFlag(Role.Tank))} " +
                   $"attackers={all.Count(role => role.HasFlag(Role.Attacker))} stealth={all.Count(role => role.HasFlag(Role.Stealth))} " +
                   $"mainHealers={all.Count(role => role.HasFlag(Role.MainHealer))} secondHealers={all.Count(role => role.HasFlag(Role.SecondHealer))}";
        }
    }
}
