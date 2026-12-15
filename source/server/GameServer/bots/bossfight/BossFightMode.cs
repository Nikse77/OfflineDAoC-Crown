using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.AI.Brain;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-14: a dedicated way to fight the long encounters: every GameEpicBoss (the dragons, King Barfog, Legion and
    /// the other Darkness Falls lords...). In the dragon raid of 14:21 the healers spent all their mana in about 30 seconds: an
    /// emergency heal (anyone of the 120-bot army below 40%) chose the instant heals first, then the big heal without a mana
    /// check, and a raid healer heals the whole army below 80%. In a boss fight the healers spare their mana; in a dragon raid
    /// the army's casters and healers also take spread-out places instead of standing in one heap at the last marker.
    /// All the thresholds are here, to be tuned after the fights.
    /// </summary>
    public static class BossFightMode
    {
        private static readonly Logger log = LoggerManager.Create(typeof(BossFightMode));

        /// <summary>A bot fights a boss when a living GameEpicBoss in combat is this near.</summary>
        public const int Radius = 7_000;
        /// <summary>The instant heals (single and group) only for a patient below this.</summary>
        public const int InstantHealBelowPercent = 25;
        /// <summary>At most one instant heal per healer in this time.</summary>
        public const long InstantHealIntervalMilliseconds = 15_000;
        /// <summary>Raid members outside the healer's own group are healed below this (80 outside a boss fight).</summary>
        public const int OutsideGroupHealBelowPercent = 60;
        public const int OutsideGroupHealBelowPercentNormally = 80;
        /// <summary>No big heal below this much mana (the efficient heal instead).</summary>
        public const int BigHealMinManaPercent = 50;
        /// <summary>Below this much mana a healer heals only its own group, and only an emergency.</summary>
        public const int OwnGroupOnlyBelowManaPercent = 25;
        /// <summary>A healer's boss-fight line in the log at most this often.</summary>
        public const long HealLogIntervalMilliseconds = 30_000;

        /// <summary>Whether an instant heal may go off: outside a boss fight always; in one only for a patient below 25%, once every 15 s. Pure.</summary>
        public static bool InstantHealAllowed(bool bossFight, int patientHealthPercent, long now, long lastInstantHealTick) =>
            !bossFight || patientHealthPercent < InstantHealBelowPercent &&
            (lastInstantHealTick <= 0 || now - lastInstantHealTick >= InstantHealIntervalMilliseconds);

        /// <summary>The health below which a raid member outside the healer's group is healed. Pure.</summary>
        public static int OutsideGroupHealBelow(bool bossFight) =>
            bossFight ? OutsideGroupHealBelowPercent : OutsideGroupHealBelowPercentNormally;

        /// <summary>Whether the big heal may be chosen in an emergency. Pure.</summary>
        public static bool BigHealAllowed(bool bossFight, int manaPercent) => !bossFight || manaPercent >= BigHealMinManaPercent;

        /// <summary>Whether the healer keeps its last mana for its own group's emergencies. Pure.</summary>
        public static bool OwnGroupOnly(bool bossFight, int manaPercent) => bossFight && manaPercent < OwnGroupOnlyBelowManaPercent;

        /// <summary>The boss a bot fights now: a living, active GameEpicBoss in combat within <see cref="Radius"/>; null when none.</summary>
        public static GameNPC BossNear(GameLiving bot)
        {
            // Out of combat there is no boss fight: no area search. Owner 2026-12-15: a healer who only heals is not in combat itself;
            // its group fighting counts.
            if (bot == null || !bot.IsAlive || bot.ObjectState != GameObject.eObjectState.Active ||
                !bot.InCombat && bot.Group?.GetMembersInTheGroup().Any(member => member.InCombat) != true)
                return null;
            GameNPC best = null;
            foreach (GameNPC npc in bot.GetNPCsInRadius((ushort)Radius))
                if (npc is GameEpicBoss && npc.IsAlive && npc.ObjectState == GameObject.eObjectState.Active && npc.InCombat &&
                    (best == null || bot.GetDistanceTo(npc) < bot.GetDistanceTo(best)))
                    best = npc;
            return best;
        }

        /// <summary>
        /// Owner 2026-12-15: the line also tells where the mana went (the heals cast by kind), how many went to the tanks and how many
        /// patients were left to another healer whose heal already covered them (the shared reservation).
        /// </summary>
        public static void LogHeal(GameBot healer, GameNPC boss, int heldInstants, int heldOthers, int heldBig, BossFightTactics.HealCounts cast)
        {
            log.Info($"BOSS_FIGHT_HEAL healer=\"{healer.Name}\" class=\"{healer.ClassName}\" boss=\"{boss?.Name}\" mana={healer.ManaPercent}% " +
                     $"heldInstant={heldInstants} heldOutsideGroup={heldOthers} heldBigHeal={heldBig} " +
                     $"cast={cast.Instant}i/{cast.Big}b/{cast.Efficient}e/{cast.Group}g/{cast.OverTime}h onTanks={cast.OnTanks} " +
                     $"coveredSkipped={cast.CoveredSkipped} companion={healer.IsTemporaryGroupHelper} region={healer.CurrentRegionID}");
        }

        // ----- spread-out places (dragon raid)

        /// <summary>The two rows of places around the boss: inside the casters' 1,500-unit spell range.</summary>
        public const int InnerRowDistance = 1_150;
        public const int OuterRowDistance = 1_400;
        /// <summary>Two places at least this far apart.</summary>
        public const int PlaceSpacing = 150;
        /// <summary>The arc of the places, centred on the side the army came from.</summary>
        public const double ArcDegrees = 140;
        /// <summary>A bot that has not reached its place in this time fights from where it stands.</summary>
        public const long PlaceWalkMilliseconds = 20_000;
        /// <summary>A bot this near its place has reached it.</summary>
        public const int PlaceArrivalRadius = 20;
        /// <summary>Owner 2026-12-14: places for the bots the two rows cannot hold: around an occupied place, 40 units away,
        /// six directions. No minimum distance between these extra places: some overlap is accepted.</summary>
        public const int ExtraPlaceSpacing = 40;
        public const int ExtraPlaceDirections = 6;

        /// <summary>
        /// The places on the two rows (inner row first), as offsets from the boss, on an arc of <see cref="ArcDegrees"/> centred
        /// on <paramref name="towardArmy"/> (the boss→army direction), <see cref="PlaceSpacing"/> apart. Pure.
        /// </summary>
        public static IReadOnlyList<Vector2> PlaceOffsets(Vector2 towardArmy)
        {
            var places = new List<Vector2>();
            if (towardArmy.LengthSquared() < 1e-6f)
                return places;
            double centre = Math.Atan2(towardArmy.Y, towardArmy.X);
            double arc = ArcDegrees * Math.PI / 180;
            foreach (int distance in new[] { InnerRowDistance, OuterRowDistance })
            {
                int count = Math.Max(1, (int)(arc * distance / PlaceSpacing) + 1);
                double step = count > 1 ? arc / (count - 1) : 0;
                // From the centre outwards, alternately on each side, so a small army stays on the army's side.
                for (int i = 0; i < count; i++)
                {
                    int k = (i + 1) / 2;
                    double angle = centre + (i % 2 == 1 ? k : -k) * step;
                    if (Math.Abs(angle - centre) > arc / 2 + 1e-9)
                        continue;
                    places.Add(new Vector2((float)(Math.Cos(angle) * distance), (float)(Math.Sin(angle) * distance)));
                }
            }
            return places;
        }

        /// <summary>The six directions around an occupied place for the bots the two rows cannot hold, at ExtraPlaceSpacing. Pure.</summary>
        public static IReadOnlyList<Vector2> ExtraPlaceOffsets()
        {
            var offsets = new Vector2[ExtraPlaceDirections];
            for (int i = 0; i < ExtraPlaceDirections; i++)
            {
                double angle = i * 2 * Math.PI / ExtraPlaceDirections;
                offsets[i] = new Vector2((float)(Math.Cos(angle) * ExtraPlaceSpacing), (float)(Math.Sin(angle) * ExtraPlaceSpacing));
            }
            return offsets;
        }

        /// <summary>Whether a bot keeps its distance in a fight: casters and support (healers, bards...).</summary>
        public static bool KeepsDistance(GameBot bot) =>
            bot?.CharacterClass != null && (BotBrain.PrefersSpellRange(bot.CharacterClass, grouped: true) ||
                                             BotPartyRoles.For((eCharacterClass)bot.CharacterClass.ID) == BotPartyRole.Support);

        /// <summary>
        /// A bot's place in one fight. Owner 2026-12-15: the place is kept once reached (or given up), so the bot holds it for the whole fight
        /// (no healer station); only the fight's end or the boss's takeoff forgets it.
        /// </summary>
        private sealed record Place(GameNPC Boss, Vector3 Point, long Since, bool Done);
        private static readonly ConcurrentDictionary<GameBot, Place> Places = new();

        /// <summary>
        /// Owner 2026-12-14: a place must see the boss with the very check a harmful cast uses (CombatLineOfSight), from the same
        /// height. The first version cast the ray from 100 units above the floor: it missed the navmesh and rejected 39 of 42
        /// places at Golestandt (19:35), while from 48 units 40 of the 42 see the dragon.
        /// </summary>
        public const int PlaceSightHeight = CombatLineOfSight.EyeHeight;

        /// <summary>
        /// Gives the army's casters and healers their places around the boss: each place on the navmesh and in line of sight of the
        /// boss (so inside its lair or room); a bot without a valid place fights from where it stands. Logs BOSS_FIGHT_SPREAD.
        /// </summary>
        public static void AssignPlaces(string fight, GameNPC boss, Vector3 armySide, IEnumerable<GameBot> army, long now)
        {
            if (boss == null)
                return;
            GameBot[] keepers = army.Where(bot => bot != null && bot.IsAlive && bot.CurrentRegionID == boss.CurrentRegionID &&
                                                  KeepsDistance(bot)).OrderBy(bot => bot.GetDistanceTo(boss)).ToArray();
            foreach (GameBot bot in keepers)
                Places.TryRemove(bot, out _);
            Vector3 centre = new(boss.X, boss.Y, boss.Z);
            Zone zone = boss.CurrentZone;
            IPathfindingMgr nav = PathfindingProvider.Instance;
            bool mesh = zone != null && nav.IsAvailable && nav.HasNavmesh(zone);
            var valid = new List<Vector3>();
            int noFloor = 0, noSight = 0;
            bool TryPlace(Vector3 wanted, out Vector3 at)
            {
                at = default;
                Vector3? floor = nav.GetClosestPoint(zone, wanted, 100, 100, 600, nav.DefaultFilters);
                if (floor is not { } point || Vector2.Distance(new(point.X, point.Y), new(wanted.X, wanted.Y)) > 120)
                {
                    noFloor++;
                    return false;
                }
                var eye = new Vector3(0, 0, PlaceSightHeight);
                if (!nav.HasLineOfSight(zone, point + eye, centre + eye, nav.DefaultFilters))
                {
                    noSight++;
                    return false;
                }
                at = point;
                return true;
            }
            if (mesh)
                foreach (Vector2 offset in PlaceOffsets(new Vector2(armySide.X - centre.X, armySide.Y - centre.Y)))
                {
                    if (valid.Count >= keepers.Length)
                        break;
                    if (TryPlace(new Vector3(centre.X + offset.X, centre.Y + offset.Y, centre.Z), out Vector3 at))
                        valid.Add(at);
                }
            int basePlaced = valid.Count;
            int needed = keepers.Length - basePlaced;
            if (mesh && needed > 0 && basePlaced > 0)
            {
                Vector3[] bases = valid.ToArray();
                int[] byAngle = Enumerable.Range(0, bases.Length)
                    .OrderBy(i => Math.Atan2(bases[i].Y - centre.Y, bases[i].X - centre.X))
                    .ToArray();
                Vector2[] satellites = ExtraPlaceOffsets().ToArray();
                int[] nextSatellite = new int[bases.Length];
                for (int e = 0; e < needed && valid.Count < keepers.Length; e++)
                {
                    int start = (int)((long)e * bases.Length / needed);
                    bool placed = false;
                    for (int step = 0; step < bases.Length && !placed; step++)
                    {
                        int b = byAngle[(start + step) % bases.Length];
                        Vector3 basePlace = bases[b];
                        for (int d = 0; d < satellites.Length; d++)
                        {
                            int di = (nextSatellite[b] + d) % satellites.Length;
                            if (TryPlace(new Vector3(basePlace.X + satellites[di].X, basePlace.Y + satellites[di].Y, centre.Z), out Vector3 at))
                            {
                                valid.Add(at);
                                nextSatellite[b] = (di + 1) % satellites.Length;
                                placed = true;
                                break;
                            }
                        }
                    }
                }
            }
            int extraPlaced = valid.Count - basePlaced;
            for (int i = 0; i < keepers.Length && i < valid.Count; i++)
                Places[keepers[i]] = new Place(boss, valid[i], now, false);
            log.Info($"BOSS_FIGHT_SPREAD fight={fight} boss=\"{boss.Name}\" casters={keepers.Length} placed={Math.Min(keepers.Length, valid.Count)} " +
                     $"satellites={extraPlaced} rejectedNoFloor={noFloor} rejectedNoSight={noSight} navmesh={mesh}");
        }

        /// <summary>The place a bot still has to walk to; null once reached, given up (20 s) or never given.</summary>
        public static Vector3? PlaceToWalk(GameBot bot, long now)
        {
            if (bot == null || !Places.TryGetValue(bot, out Place place) || place.Done || !StillValid(bot, place))
                return null;
            if (!PlaceStillToWalk(Vector2.Distance(new(bot.X, bot.Y), new(place.Point.X, place.Point.Y)), now - place.Since))
            {
                Places.TryUpdate(bot, place with { Done = true }, place);
                return null;
            }
            return place.Point;
        }

        /// <summary>Owner 2026-12-15: whether the bot was given a place in the fight under way (walking to it, or holding it).</summary>
        public static bool HoldsPlace(GameBot bot) => bot != null && Places.TryGetValue(bot, out Place place) && StillValid(bot, place);

        /// <summary>
        /// A place counts only while its boss is alive in the world near the bot: a raid that ended without forgetting its places (an event
        /// closed elsewhere) must not keep a healer off its station forever. A stale place is forgotten here.
        /// </summary>
        private static bool StillValid(GameBot bot, Place place)
        {
            GameNPC boss = place.Boss;
            if (boss != null && boss.IsAlive && boss.ObjectState == GameObject.eObjectState.Active &&
                bot.CurrentRegionID == boss.CurrentRegionID && bot.IsWithinRadius(boss, Radius))
                return true;
            Places.TryRemove(new KeyValuePair<GameBot, Place>(bot, place));
            return false;
        }

        /// <summary>
        /// Owner 2026-12-15: in the 17:24 dragon raid the melee attacked at once, while the casters and healers were still walking to their
        /// places, and the dragon struck them on the way. The army waits until every living bot with a place has reached it (or the 20 s of
        /// the walk have run out); a boss already fighting ends the wait at once. Pure.
        /// </summary>
        public static bool PositioningOver(bool bossInCombat, bool someoneStillWalking) => bossInCombat || !someoneStillWalking;

        /// <summary>Whether the army facing <paramref name="boss"/> still waits for its casters and healers to take their places.</summary>
        public static bool StillPositioning(GameNPC boss, long now)
        {
            if (boss == null)
                return false;
            bool walking = false;
            foreach (var entry in Places)
            {
                Place place = entry.Value;
                GameBot bot = entry.Key;
                if (place.Done || place.Boss != boss || !bot.IsAlive || bot.ObjectState != GameObject.eObjectState.Active)
                    continue;
                if (PlaceStillToWalk(Vector2.Distance(new(bot.X, bot.Y), new(place.Point.X, place.Point.Y)), now - place.Since))
                {
                    walking = true;
                    break;
                }
            }
            return !PositioningOver(boss.InCombat, walking);
        }

        /// <summary>Whether a bot still walks to its place: not yet within 20 units and for at most 20 seconds. Pure.</summary>
        public static bool PlaceStillToWalk(float distance, long walkingMilliseconds) =>
            distance > PlaceArrivalRadius && walkingMilliseconds < PlaceWalkMilliseconds;

        /// <summary>Forgets the places (the fight ended or the boss took off).</summary>
        public static void ClearPlaces(IEnumerable<GameBot> army)
        {
            foreach (GameBot bot in army)
                Places.TryRemove(bot, out _);
        }
    }
}
