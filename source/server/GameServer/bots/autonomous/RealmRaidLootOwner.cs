using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>Receives each real drop once, sharing it across the nearby expedition.</summary>
    public sealed class RealmRaidLootOwner : IGameStaticItemOwner
    {
        public sealed class Ledger
        {
            internal readonly Dictionary<long, int> ItemsReceived = new();
            /// <summary>Owner 2026-12-19: the items each player received, by the player's InternalID.</summary>
            internal readonly Dictionary<string, int> PlayerItemsReceived = new();
        }
        private readonly GameBot[] _members;
        private readonly GamePlayer[] _players;
        private readonly Ledger _ledger;
        internal IReadOnlyList<GameBot> Members => _members;
        internal IReadOnlyList<GamePlayer> Players => _players;
        public string Name => "Realm expedition loot";
        public object GameStaticItemOwnerComparand => this;

        /// <summary>
        /// <paramref name="players"/> (owner 2026-12-19, the dragon raid: "dividere i drop del drago tra i giocatori presenti prima
        /// che tra i bot", option A) receive each item first, the one with the fewest items so far first; a bot gets an item only
        /// when no player can take it (a full backpack). The relic raids pass none. Money is shared by the bots as before.
        /// </summary>
        public RealmRaidLootOwner(GameBot[] members, Ledger ledger, GamePlayer[] players = null)
        {
            _members = members.Where(b => b != null).Distinct().ToArray();
            _players = players?.Where(p => p != null).Distinct().ToArray() ?? [];
            _ledger = ledger;
        }

        /// <summary>Recipients in turn: the fewest items received first, ties broken by <paramref name="tieBreak"/>. Pure.</summary>
        public static IEnumerable<T> FewestFirst<T>(IEnumerable<T> recipients, Func<T, int> received, Func<T, int> tieBreak) =>
            recipients.OrderBy(received).ThenBy(tieBreak);

        public TryPickUpResult TryAutoPickUpItem(WorldInventoryItem item)
        {
            item.AssertLockAcquisition();
            lock (_ledger)
            {
                // The player is given the item whatever its autoloot setting, else the bots would have it.
                foreach (GamePlayer player in FewestFirst(_players.Where(p => PlayerEligible(p, item)),
                             p => _ledger.PlayerItemsReceived.GetValueOrDefault(p.InternalID), _ => Random.Shared.Next()))
                {
                    if (player.TryPickUpItem(player, item) != TryPickUpResult.Success) continue;
                    _ledger.PlayerItemsReceived[player.InternalID] = _ledger.PlayerItemsReceived.GetValueOrDefault(player.InternalID) + 1;
                    return TryPickUpResult.Success;
                }
                foreach (GameBot bot in FewestFirst(_members.Where(b => Eligible(b, item)),
                             b => _ledger.ItemsReceived.GetValueOrDefault(b.DatabaseID), _ => Random.Shared.Next()))
                {
                    TryPickUpResult result = bot.TryAutoPickUpItem(item);
                    if (result != TryPickUpResult.Success) continue;
                    _ledger.ItemsReceived[bot.DatabaseID] = _ledger.ItemsReceived.GetValueOrDefault(bot.DatabaseID) + 1;
                    return result;
                }
            }
            return TryPickUpResult.Blocked;
        }

        public TryPickUpResult TryAutoPickUpMoney(GameMoney money)
        {
            money.AssertLockAcquisition();
            // Use the same lock as normal bot currency transactions, but only live
            // records. Validate every share before mutation; no synchronous DB lookup.
            lock (typeof(AutonomousBotEconomy))
            {
                GameBot[] recipients = _members.Where(b => Eligible(b, money) && b.PersistentRecord != null).ToArray();
                if (!TryAllocateMoney(recipients.Select(b => b.PersistentRecord).ToArray(), money.Value))
                    return TryPickUpResult.Blocked;
                money.Value = 0; // Paid bags can never be paid again, including after a save-queue failure.
                money.RemoveFromWorld();
                foreach (GameBot bot in recipients)
                    AutonomousBotStatusPersistence.Queue(bot);
            }
            return TryPickUpResult.Success;
        }

        // Caller holds the normal economy lock. Validate the entire allocation
        // first so overflow cannot leave a partially paid raid or consume a bag.
        internal static bool TryAllocateMoney(OfflineWorldBotRecord[] records, long copper)
        {
            if (records.Length == 0 || copper < 0 || records.Any(r => r == null) ||
                records.Distinct().Count() != records.Length) return false;
            long quotient = copper / records.Length, remainder = copper % records.Length;
            for (int i = 0; i < records.Length; i++)
                if (records[i].MoneyCopper > long.MaxValue - quotient - (i < remainder ? 1 : 0)) return false;
            string now = DateTime.UtcNow.ToString("O");
            for (int i = 0; i < records.Length; i++)
            {
                records[i].MoneyCopper += quotient + (i < remainder ? 1 : 0);
                records[i].LastUpdateUtc = now;
                records[i].Dirty = true;
            }
            return true;
        }

        private static bool Eligible(GameBot bot, GameObject drop) => bot.IsAutonomousWorldBot && !bot.IsTemporaryGroupHelper &&
            bot.ObjectState == GameObject.eObjectState.Active && bot.CurrentRegionID == drop.CurrentRegionID &&
            bot.IsWithinRadius(drop, WorldMgr.VISIBILITY_DISTANCE) &&
            AutonomousBotRegistry.TryGet(bot.DatabaseID, out var current) && ReferenceEquals(current, bot);
        private static bool PlayerEligible(GamePlayer player, GameObject drop) =>
            player.ObjectState == GameObject.eObjectState.Active && player.CurrentRegionID == drop.CurrentRegionID &&
            player.IsWithinRadius(drop, WorldMgr.VISIBILITY_DISTANCE);
        public TryPickUpResult TryPickUpMoney(GamePlayer source, GameMoney money) => TryPickUpResult.DoesNotWant;
        public TryPickUpResult TryPickUpItem(GamePlayer source, WorldInventoryItem item) => TryPickUpResult.DoesNotWant;
    }
}
