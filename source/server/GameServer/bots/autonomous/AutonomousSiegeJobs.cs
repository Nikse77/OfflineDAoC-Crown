using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.Keeps;

namespace DOL.GS
{
    /// <summary>Bounded per-keep jobs. Weak references and expiring leases cannot retain removed bots.</summary>
    public static class AutonomousSiegeJobs
    {
        private sealed record Lease(WeakReference<GameBot> Bot, long Until, BotSiegeKind Kind);
        private static readonly object Gate = new();
        private static readonly Dictionary<(ushort Region, string Keep, eRealm Realm, int Slot), Lease> Jobs = new();
        // Run 2026-10-07 (Midgard on Caer Erasleigh): 17 attackers got two jobs, a carried catapult took one, and a
        // single ram wore the gate down 3% a minute. A small force still brings one ram; an army brings both rams and
        // the trebuchet.
        public static int Slots(int present) => present < 4 ? 0 : present < 8 ? 1 : present < 24 ? 3 : present < 64 ? 5 : 6;
        public static bool CanOperate(eCharacterClass characterClass) => characterClass is
            eCharacterClass.Armsman or eCharacterClass.Mercenary or eCharacterClass.Paladin or eCharacterClass.Reaver or eCharacterClass.Scout or
            eCharacterClass.Warrior or eCharacterClass.Berserker or eCharacterClass.Savage or eCharacterClass.Thane or
            eCharacterClass.Hero or eCharacterClass.Champion or eCharacterClass.Blademaster or eCharacterClass.Ranger or eCharacterClass.Valewalker;
        public static bool Eligible(GameBot bot) => bot is { IsAutonomousWorldBot: true, IsPlayerLedGroup: false, IsAlive: true } &&
            bot.CharacterClass != null && CanOperate((eCharacterClass)bot.CharacterClass.ID);

        /// <summary>Attackers: two rams, the trebuchet (triple damage against doors), a catapult, ballistas.
        /// Defense no longer uses siege jobs: defenders patrol the keep with their normal class AI.</summary>
        public static BotSiegeKind SlotKind(int index) =>
            index < 2 ? BotSiegeKind.Ram : index == 2 ? BotSiegeKind.Trebuchet : index == 3 ? BotSiegeKind.Catapult : BotSiegeKind.Ballista;

        /// <summary>Slot search order: slots matching a kit the bot already carries come first.</summary>
        public static int[] SlotOrder(int count, BotSiegeKind? carried) =>
            Enumerable.Range(0, count).OrderBy(index => carried.HasValue && SlotKind(index) == carried.Value ? 0 : 1)
                .ThenBy(index => index).ToArray();

        /// <summary>
        /// Owner 2026-11-28: a squad member keeps an assigned job anywhere, and may take a free
        /// one beside the assaulted keep; elsewhere it follows the squad. Before this, only the
        /// leader reached the siege selector, so a healer leader left the ram unmanned.
        /// </summary>
        public static bool SquadMemberMayOperate(bool eligible, bool assault, bool tooFew, bool holdsJob,
            bool nearKeep, bool allowAcquire) =>
            eligible && assault && !tooFew && (holdsJob || allowAcquire && nearKeep);

        /// <summary>
        /// Owner 2026-12-08: "un gruppo può avere più arieti oppure 1 sola arma di altro tipo". The group goes with its operator
        /// to the engine (EscortedOperator), so a group mans rams (both at the same door) or a single other engine, never a mix.
        /// <paramref name="groupKinds"/> are the engines the bot's party mates already hold. Pure.
        /// </summary>
        public static bool GroupMayTake(IReadOnlyCollection<BotSiegeKind> groupKinds, BotSiegeKind kind) =>
            groupKinds.Count == 0 || kind == BotSiegeKind.Ram && groupKinds.All(held => held == BotSiegeKind.Ram);

        /// <summary>
        /// Owner 2026-12-08: "l'operatore deve andare a montare le armi d'assedio con tutto il gruppo al seguito". The party
        /// mate of this leader that is walking to its engine spot or working its engine, the nearest first; null when none.
        /// </summary>
        public static GameBot EscortedOperator(GameBot leader)
        {
            if (leader?.Group == null) return null;
            return leader.Group.GetMembersInTheGroup().OfType<GameBot>()
                .Where(member => member != leader && member.IsAlive && member.CurrentRegionID == leader.CurrentRegionID &&
                                 IsSiegeOperator(member))
                .OrderBy(member => leader.GetDistanceTo(member))
                .FirstOrDefault();
        }

        public static bool Holds(GameBot bot) =>
            bot != null && bot.TempProperties.GetProperty<long>("SiegeJobUntil") > GameLoop.GameLoopTime;

        /// <summary>Owner 2026-12-05: an operator owns an active engine or is actually walking to its
        /// verified engine spot. A job holder blocked at the keep (no free slot, no placement) returns
        /// to normal group duty instead of staying an operator forever.</summary>
        public const string EnRouteUntilProperty = "SiegeEnRouteUntil";

        public static bool IsSiegeOperator(GameBot bot, int nearKeepRadius = 6000)
        {
            if (!Holds(bot)) return false;
            if (AutonomousSiegeOwnership.All(bot).Length > 0) return true;
            return EnRouteToEngine(bot, nearKeepRadius);
        }

        private static bool EnRouteToEngine(GameBot bot, int radius) =>
            bot.TempProperties.GetProperty<long>(EnRouteUntilProperty) > GameLoop.GameLoopTime &&
            NearAssignedKeep(bot, radius);

        private static bool NearAssignedKeep(GameBot bot, int radius)
        {
            lock (Gate)
            {
                foreach (var entry in Jobs)
                {
                    if (!entry.Value.Bot.TryGetTarget(out GameBot owner) || owner != bot) continue;
                    if (!entry.Key.Keep.StartsWith("rvr-keep-", StringComparison.Ordinal)) continue;
                    if (!int.TryParse(entry.Key.Keep.AsSpan("rvr-keep-".Length), out int keepId)) continue;
                    AbstractGameKeep keep = GameServer.KeepManager?.GetKeepByID(keepId);
                    return keep != null && keep.CurrentRegion == bot.CurrentRegion &&
                        bot.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z)) <= radius;
                }
            }
            return false;
        }

        public static bool TryAcquire(GameBot bot, string keep, int present, bool enemyEngines,
            out BotSiegeKind kind, out int slot, ushort? destinationRegion = null, BotSiegeKind? carried = null)
        {
            kind = default; slot = -1;
            // Owner 2026-12-05: a party leader stays with its group; another member mans the engine.
            if (!Eligible(bot) || bot.Group?.LivingLeader == bot) return false;
            ushort region = destinationRegion ?? bot.CurrentRegionID;
            lock (Gate)
            {
                long now = GameLoop.GameLoopTime;
                foreach (var key in Jobs.Where(p => p.Value.Until < now || !p.Value.Bot.TryGetTarget(out GameBot b) || !b.IsAlive ||
                    b.ObjectState != GameObject.eObjectState.Active).Select(p => p.Key).ToArray()) Jobs.Remove(key);
                var existing = Jobs.FirstOrDefault(p => p.Key.Keep == keep && p.Key.Realm == bot.Realm &&
                    p.Key.Region == region && p.Value.Bot.TryGetTarget(out GameBot b) && b == bot);
                if (existing.Value != null)
                {
                    Jobs[existing.Key] = existing.Value with { Until = now + 120_000 };
                    bot.TempProperties.SetProperty("SiegeJobUntil", now + 120_000);
                    kind = existing.Value.Kind; slot = existing.Key.Slot; return true;
                }
                BotSiegeKind[] groupKinds = bot.Group == null ? [] : Jobs
                    .Where(p => p.Value.Bot.TryGetTarget(out GameBot mate) && mate != bot && mate.Group == bot.Group)
                    .Select(p => p.Value.Kind).ToArray();
                foreach (int index in SlotOrder(Math.Min(Slots(present), 6), carried))
                {
                    var key = (region, keep, bot.Realm, index);
                    if (Jobs.ContainsKey(key)) continue;
                    kind = SlotKind(index);
                    if (kind == BotSiegeKind.Ballista && !enemyEngines) continue;
                    if (!GroupMayTake(groupKinds, kind)) continue;
                    Jobs[key] = new(new(bot), now + 120_000, kind);
                    bot.TempProperties.SetProperty("SiegeJobUntil", now + 120_000);
                    slot = index; return true;
                }
                return false;
            }
        }
        public static void Release(GameBot bot)
        {
            bot?.TempProperties.SetProperty("SiegeJobUntil", 0L);
            lock (Gate) foreach (var key in Jobs.Where(p => p.Value.Bot.TryGetTarget(out GameBot b) && b == bot).Select(p => p.Key).ToArray()) Jobs.Remove(key);
        }
        public static void Refresh(GameBot bot)
        {
            lock (Gate) foreach (var key in Jobs.Where(p => p.Value.Bot.TryGetTarget(out GameBot b) && b == bot).Select(p=>p.Key).ToArray())
                Jobs[key] = Jobs[key] with { Until = GameLoop.GameLoopTime + 120_000 };
            bot.TempProperties.SetProperty("SiegeJobUntil", GameLoop.GameLoopTime + 120_000);
        }
    }
}
