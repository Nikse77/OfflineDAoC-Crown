using System;
using System.Collections;
using System.Linq;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS
{
    public enum eRelicType : int
    {
        Invalid = -1,
        Strength = 0,
        Magic = 1
    }

    public class GameRelic : GameStaticItem
    {
        private static readonly Logger log = LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public const string PLAYER_CARRY_RELIC_WEAK = "IAmCarryingARelic";
        private const int RELIC_EFFECT_INTERVAL = 4000;

        private GameInventoryItem _item;
        private ECSGameTimer _currentCarrierTimer;
        private DbRelic _dbRelic;
        private ECSGameTimer _returnRelicTimer;
        private long _timeRelicOnGround;
        private GameRelicPad _returnRelicPad;

        public DateTime LastCaptureDate { get; set; } = DateTime.Now;
        public eRelicType RelicType { get; private set; }
        public eRealm OriginalRealm { get; private set; }
        public eRealm LastRealm { get; private set; } = eRealm.None;
        public GameRelicPad CurrentRelicPad { get; private set; }
        public GameLiving CurrentCarrier { get; private set; }
        private readonly object _custodyLock = new();
        /// <summary>Owner 2026-12-09: a GamePlayer is not an IGamePlayer either; a player got no inventory and could never pick a relic up.</summary>
        public static IGameInventory InventoryOf(GameLiving living) => living is GamePlayer player ? player.Inventory : (living as IGamePlayer)?.Inventory;
        /// <summary>
        /// Owner 2026-12-09: GamePlayer is not an IGamePlayer, so a real player got null here. The carrier timer sent the relic's
        /// glow to the players around a bot carrier, threw, and the timer service took the bot out of the world: every bot that
        /// picked the relic up vanished 4 seconds later and dropped it. A player gets its own packet lib, a bot its dummy one.
        /// </summary>
        public static IPacketLib OutputOf(GameLiving living) => living is GamePlayer player ? player.Out : (living as IGamePlayer)?.Out;
        public bool IsMounted => CurrentRelicPad != null;
        public static int ReturnRelicInterval => Properties.RELIC_RETURN_TIME * 1000;

        public GameRelic() : base()
        {
            m_saveInDB = true;
        }

        public GameRelic(DbRelic obj) : this()
        {
            LoadFromDatabase(obj);
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            return TryPickup(player);
        }

        public bool TryPickup(GameLiving player)
        {
            lock (_custodyLock)
                return PickupCore(player);
        }

        private bool PickupCore(GameLiving player)
        {
            if (player is not (IGamePlayer or GamePlayer) || InventoryOf(player) == null)
                return false;

            // A carried relic is out of the world. One that is in the world with a carrier still recorded is a broken
            // hand-off (2026-10-30 livestream: a bot "dropped" it and nobody could pick it up again, with no message).
            if (CurrentCarrier != null && ObjectState == eObjectState.Active)
                ClearStaleCarrier();

            if (CurrentCarrier != null)
            {
                OutputOf(player)?.SendMessage($"{CurrentCarrier.Name} is already carrying {GetName(0, false)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (ObjectState != eObjectState.Active)
                return false;

            if (!player.IsWithinRadius(this, WorldMgr.INTERACT_DISTANCE))
            {
                OutputOf(player)?.SendMessage($"{GetName(0, true)} is too far away.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (player.TempProperties.GetProperty<GameRelic>(PLAYER_CARRY_RELIC_WEAK) != null)
            {
                OutputOf(player).SendMessage("You are already carrying a relic.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (!player.IsAlive)
            {
                OutputOf(player).SendMessage($"You cannot pickup {GetName(0, false)}. You are dead!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (player.IsStealthed)
            {
                OutputOf(player).SendMessage("You cannot carry a relic while stealthed.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (IsMounted)
            {
                if (player.Realm == Realm)
                {
                    OutputOf(player).SendMessage($"You cannot pickup {GetName(0, false)}. It is owned by your realm.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                if (!RelicMgr.CanPickupRelicFromShrine(player, this))
                {
                    OutputOf(player).SendMessage($"You cannot pickup {GetName(0, false)}. You need to capture your realm's {Enum.GetName(RelicType)} relic first.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }
            }

            // Owner 2026-12-09: "togli questa regola". A relic is taken from its pad with no count of attackers around it
            // (it took relic_players_required_on_pad, 8, of another realm within 500 units).

            if (!InventoryOf(player).AddItem(eInventorySlot.FirstEmptyBackpack, _item))
            {
                OutputOf(player).SendMessage("You don't have enough space in your backpack to carry this.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Other, _item.Template, _item.Count);
            if (log.IsInfoEnabled)
                log.Info($"RELIC_PICKUP relic=\"{Name}\" carrier={player.Name} bot={player is GameBot} mounted={IsMounted} region={CurrentRegionID} x={X} y={Y} z={Z}");
            CurrentCarrier = player;
            player.TempProperties.SetProperty(PLAYER_CARRY_RELIC_WEAK, this);
            OutputOf(player).SendUpdateMaxSpeed();

            if (IsMounted)
            {
                CurrentRelicPad.RemoveRelic(this);
                _returnRelicPad = CurrentRelicPad;
                LastRealm = CurrentRelicPad.Realm;
                CurrentRelicPad = null;
            }

            RemoveFromWorld();
            Realm = 0;
            SaveIntoDatabase();
            SetHandlers(player, true);
            StartPlayerTimer(player);

            if (_returnRelicTimer != null)
            {
                _returnRelicTimer.Stop();
                _returnRelicTimer = null;
            }

            return true;
        }

        public bool RelicPadTakesOver(GameRelicPad pad, bool returning)
        {
            lock (_custodyLock)
                return MountCore(pad, returning);
        }

        private bool MountCore(GameRelicPad pad, bool returning)
        {
            if (pad == null || (!returning && (CurrentCarrier == null || !CurrentCarrier.IsAlive ||
                CurrentCarrier.Realm != pad.Realm || RelicType != pad.PadType ||
                !CurrentCarrier.IsWithinRadius(pad, 250))))
                return false;
            if (!pad.MountRelic(this, returning))
                return false;

            LastRealm = pad.Realm;
            CurrentRelicPad = pad;
            PlayerLoosesRelic(true);
            SaveIntoDatabase();
            AddToWorld();
            return true;
        }

        public override IList GetExamineMessages(GamePlayer player)
        {
            IList messages = base.GetExamineMessages(player);
            messages.Add(IsMounted ? $"It is owned by {(player.Realm == Realm ? "your realm" : GlobalConstants.RealmToName(Realm))}." : "It is without owner, take it!");
            return messages;
        }

        public override void LoadFromDatabase(DataObject obj)
        {
            InternalID = obj.ObjectId;
            _dbRelic = obj as DbRelic;
            CurrentRegionID = (ushort) _dbRelic.Region;
            X = _dbRelic.X;
            Y = _dbRelic.Y;
            Z = _dbRelic.Z;
            Heading = (ushort) _dbRelic.Heading;
            RelicType = (eRelicType) _dbRelic.relicType;
            Realm = (eRealm) _dbRelic.Realm;
            OriginalRealm = (eRealm) _dbRelic.OriginalRealm;
            LastRealm = (eRealm) _dbRelic.LastRealm;
            LastCaptureDate = _dbRelic.LastCaptureDate;
            Emblem = 0;
            Level = 99;

            MiniTemp template = GetRelicTemplate(OriginalRealm, RelicType);
            m_name = template.Name;
            m_model = template.Model;

            DbItemTemplate itemTemplate = new()
            {
                Name = Name,
                Object_Type = (int) eObjectType.Magical,
                Model = Model,
                IsDropable = true,
                IsPickable = false,
                Level = 99,
                Quality = 100,
                Price = 0,
                PackSize = 1,
                AllowAdd = false,
                Weight = 1000,
                Id_nb = "GameRelic",
                IsTradable = false,
                ClassType = "DOL.GS.GameInventoryRelic"
            };

            _item = GameInventoryItem.Create(itemTemplate);
        }

        public override void SaveIntoDatabase()
        {
            _dbRelic.Realm = (int) Realm;
            _dbRelic.OriginalRealm = (int) OriginalRealm;
            _dbRelic.LastRealm = (int) LastRealm;
            _dbRelic.Heading = Heading;
            _dbRelic.Region = CurrentRegionID;
            _dbRelic.relicType = (int) RelicType;
            _dbRelic.X = X;
            _dbRelic.Y = Y;
            _dbRelic.Z = Z;
            _dbRelic.LastCaptureDate = LastCaptureDate;

            if (InternalID == null)
            {
                GameServer.Database.AddObject(_dbRelic);
                InternalID = _dbRelic.ObjectId;
            }
            else
                GameServer.Database.SaveObject(_dbRelic);
        }

        protected virtual void Update()
        {
            if (_item == null || CurrentCarrier == null)
                return;

            CurrentRegionID = CurrentCarrier.CurrentRegionID;
            X = CurrentCarrier.X;
            Y = CurrentCarrier.Y;
            Z = CurrentCarrier.Z;
            Heading = CurrentCarrier.Heading;
        }

        protected virtual void PlayerLoosesRelic(bool removeFromInventory)
        {
            if (CurrentCarrier == null)
                return;

            GameLiving player = CurrentCarrier;
            // Capture the exact drop location before clearing custody. Mounted
            // relics already received their destination position from the pad.
            if (!IsMounted)
                Update();

            if (player.TempProperties.GetProperty<GameRelic>(PLAYER_CARRY_RELIC_WEAK) == null)
            {
                if (log.IsWarnEnabled)
                    log.Warn($"GameRelic: {player.Name} has already lost {Name}");

                return;
            }

            if (removeFromInventory)
            {
                lock (InventoryOf(player).Lock)
                {
                    bool success = InventoryOf(player).RemoveItem(_item);
                    InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Other, _item.Template, _item.Count);

                    if (log.IsDebugEnabled)
                        log.Debug($"Remove {_item.Name} from {player.Name}'s Inventory {(success ? "successfully." : "with errors.")}");
                }
            }

            SetHandlers(player, false);
            StartPlayerTimer(null);
            player.TempProperties.RemoveProperty(PLAYER_CARRY_RELIC_WEAK);
            CurrentCarrier = null;
            OutputOf(player).SendUpdateMaxSpeed();

            if (IsMounted == false)
            {
                _timeRelicOnGround = GameLoop.GameLoopTime;
                _returnRelicTimer = new(this, ReturnRelicTick, RELIC_EFFECT_INTERVAL);

                if (log.IsDebugEnabled)
                    log.Debug($"{Name} dropped, return timer for relic set to {ReturnRelicInterval / 1000} seconds.");

                Update();
                SaveIntoDatabase();
                AddToWorld();
            }
        }

        protected virtual int ReturnRelicTick(ECSGameTimer timer)
        {
            if (GameLoop.GameLoopTime - _timeRelicOnGround < ReturnRelicInterval)
            {
                ushort effectID = (ushort) Util.Random(5811, 5815);

                foreach (GamePlayer ppl in GetPlayersInRadius(WorldMgr.ClientVisibilityDistance))
                    ppl.Out.SendSpellEffectAnimation(this, this, effectID, 0, false, 0x01);

                return RELIC_EFFECT_INTERVAL;
            }

            if (_returnRelicPad != null)
            {
                if (log.IsDebugEnabled)
                    log.Debug($"Relic {Name} is lost and returns to {_returnRelicPad}");

                RemoveFromWorld();
                RelicPadTakesOver(_returnRelicPad, true);
                SaveIntoDatabase();
                AddToWorld();
            }
            else
            {
                if (log.IsErrorEnabled)
                    log.Error($"Relic {Name} is lost and ReturnRelicPad is null!");
            }

            _returnRelicTimer.Stop();
            _returnRelicTimer = null;
            return 0;
        }

        protected virtual void StartPlayerTimer(GameLiving player)
        {
            if (player != null)
            {
                if (_currentCarrierTimer != null)
                {
                    if (log.IsWarnEnabled)
                        log.Warn("PlayerTimer already set on a player, stopping timer!");

                    _currentCarrierTimer.Stop();
                    _currentCarrierTimer = null;
                }
                
                _currentCarrierTimer = new(player, CarrierTimerTick);
                _currentCarrierTimer.Start(RELIC_EFFECT_INTERVAL);
            }
            else
            {
                if (_currentCarrierTimer != null)
                {
                    _currentCarrierTimer.Stop();
                    _currentCarrierTimer = null;
                }
            }
        }

        /// <summary>
        /// Whether the carrier timer drops the relic. Owner 2026-12-09: the porter moves a bot carrier from a timer that runs in
        /// parallel with this one; a bot out of the world for its own move (a porter crossing) is not "left-world". Pure.
        /// </summary>
        public static bool CarrierLost(bool alive, bool active, bool stealthed, bool movingOnPurpose) =>
            !alive || stealthed || !active && !movingOnPurpose;

        private int CarrierTimerTick(ECSGameTimer timer)
        {
            if (CurrentCarrier == null)
                return 0;
            bool movingOnPurpose = CurrentCarrier is GameBot { IsIntentionalWorldMove: true };
            if (CarrierLost(CurrentCarrier.IsAlive, CurrentCarrier.ObjectState == eObjectState.Active, CurrentCarrier.IsStealthed, movingOnPurpose))
            {
                DropFromCarrier(CurrentCarrier, !CurrentCarrier.IsAlive ? "dead" : CurrentCarrier.IsStealthed ? "stealthed" : "left-world");
                return 0;
            }
            // Mid-crossing: look again next tick, once the bot is in the world on the far side.
            if (CurrentCarrier.ObjectState != eObjectState.Active)
                return RELIC_EFFECT_INTERVAL;
            Update();

            // A bot carrier (a /raid or group companion, which the pad's area never sees) captures the relic at its
            // realm's matching shrine like a player walking onto it (2026-10-30).
            if (CurrentCarrier is GameBot carrierBot)
            {
                GameRelicPad home = RelicMgr.GetPadsSnapshot().FirstOrDefault(pad => pad.Realm == carrierBot.Realm &&
                    pad.PadType == RelicType && pad.CurrentRegionID == carrierBot.CurrentRegionID &&
                    pad.MountedRelics.Count < 3 && carrierBot.IsWithinRadius(pad, 250));
                if (home != null && RelicPadTakesOver(home, false))
                {
                    if (log.IsInfoEnabled)
                        log.Info($"RELIC_CAPTURE relic=\"{Name}\" carrier={carrierBot.Name} pad=\"{home.Name}\"");
                    return 0;
                }
            }

            // Disabled for OF.
            /*if (!GameServer.KeepManager.FrontierRegionsList.Contains(CurrentRegionID) == false)
            {
                if (log.IsDebugEnabled)
                    log.Debug($"{Name} taken out of frontiers, relic returned to previous pad.");

                RelicPadTakesOver(_returnRelicPad, true);
                SaveIntoDatabase();
                AddToWorld();
                return 0;
            }*/

            if (CurrentCarrier != null && InventoryOf(CurrentCarrier).GetFirstItemByID(_item.Id_nb, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) == null)
            {
                GameLiving carrier = CurrentCarrier;
                if (carrier is GameBot && InventoryOf(carrier).AddItem(eInventorySlot.FirstEmptyBackpack, _item))
                {
                    if (log.IsWarnEnabled)
                        log.Warn($"RELIC_ITEM_RESTORED relic=\"{Name}\" carrier={carrier.Name}: the relic was missing from the bot's bag");
                    return RELIC_EFFECT_INTERVAL;
                }

                if (log.IsWarnEnabled)
                    log.Warn($"RELIC_DROP relic=\"{Name}\" carrier={carrier.Name} reason=not-in-backpack");

                lock (_custodyLock)
                {
                    if (CurrentCarrier != carrier)
                        return 0;
                    if (!RelicPadTakesOver(_returnRelicPad, true))
                    {
                        // No pad to go back to: it falls where the carrier stands, free to pick up.
                        Realm = eRealm.None;
                        PlayerLoosesRelic(false);
                    }
                }
                return 0;
            }

            ushort effectID = (ushort) Util.Random(5811, 5815);

            foreach (GamePlayer player in CurrentCarrier.GetPlayersInRadius(WorldMgr.ClientVisibilityDistance))
                OutputOf(player).SendSpellEffectAnimation(CurrentCarrier, CurrentCarrier, effectID, 0, false, 0x01);

            return RELIC_EFFECT_INTERVAL;
        }

        /// <summary>The events that end a carry: the player events apply to a player only.</summary>
        private static readonly DOLEvent[] CarrierEvents =
        [
            GamePlayerEvent.Quit,
            GameLivingEvent.Dying,
            GamePlayerEvent.StealthStateChanged,
            GamePlayerEvent.Linkdeath,
            PlayerInventoryEvent.ItemDropped
        ];

        /// <summary>
        /// Owner 2026-12-09: "la reliquia deve cadere alla morte del portatore". A bot carrier is not a GamePlayer: the
        /// player events threw on it, so neither the death handler nor the carrier timer was ever set and a bot that died
        /// kept the relic (Berifrey, raid of 2026-12-09 15:26). Only the events valid for the carrier are hooked. Pure.
        /// </summary>
        public static DOLEvent[] CarrierEventsFor(object carrier) =>
            carrier == null ? [] : CarrierEvents.Where(e => e.IsValidFor(carrier)).ToArray();

        protected virtual void SetHandlers(GameLiving player, bool activate)
        {
            foreach (DOLEvent e in CarrierEventsFor(player))
            {
                if (activate)
                    GameEventMgr.AddHandler(player, e, new(PlayerAbsence));
                else
                    GameEventMgr.RemoveHandler(player, e, new(PlayerAbsence));
            }
        }

        protected void PlayerAbsence(DOLEvent e, object sender, EventArgs args)
        {
            if (e == PlayerInventoryEvent.ItemDropped)
            {
                ItemDroppedEventArgs idArgs = args as ItemDroppedEventArgs;

                if (idArgs.SourceItem.Name != _item.Name)
                    return;

                idArgs.GroundItem.RemoveFromWorld();
                lock (_custodyLock)
                {
                    Realm = eRealm.None;
                    PlayerLoosesRelic(false);
                }
                return;
            }

            DropFromCarrier(sender as GameLiving, e?.Name ?? "event");
        }

        public void DropFromCarrier(GameLiving carrier, string reason = "dropped")
        {
            lock (_custodyLock)
            {
                if (carrier != CurrentCarrier || carrier == null)
                    return;
                if (log.IsInfoEnabled)
                    log.Info($"RELIC_DROP relic=\"{Name}\" carrier={carrier.Name} bot={carrier is GameBot} reason={reason} region={carrier.CurrentRegionID} x={carrier.X} y={carrier.Y} z={carrier.Z}");
                Realm = eRealm.None;
                PlayerLoosesRelic(true);
            }
        }

        /// <summary>Clears a carrier left recorded on a relic that is back in the world, so it can be picked up.</summary>
        private void ClearStaleCarrier()
        {
            GameLiving carrier = CurrentCarrier;
            if (carrier == null)
                return;
            if (log.IsWarnEnabled)
                log.Warn($"RELIC_STALE_CARRIER relic=\"{Name}\" carrier={carrier.Name}: in the world with a carrier recorded, carrier cleared");
            if (carrier.TempProperties.GetProperty<GameRelic>(PLAYER_CARRY_RELIC_WEAK) == this)
                carrier.TempProperties.RemoveProperty(PLAYER_CARRY_RELIC_WEAK);
            SetHandlers(carrier, false);
            StartPlayerTimer(null);
            IGameInventory inventory = InventoryOf(carrier);
            if (inventory != null)
                lock (inventory.Lock)
                    inventory.RemoveItem(_item);
            CurrentCarrier = null;
            OutputOf(carrier)?.SendUpdateMaxSpeed();
        }

        public static bool IsPlayerCarryingRelic(GameLiving player)
        {
            return player?.TempProperties?.GetProperty<GameRelic>(PLAYER_CARRY_RELIC_WEAK) != null;
        }

        public static MiniTemp GetRelicTemplate(eRealm realm, eRelicType relicType)
        {
            MiniTemp template = new();

            switch (realm)
            {
                case eRealm.Albion:
                {
                    if (relicType is eRelicType.Magic)
                    {
                        template.Name = "Merlin's Staff";
                        template.Model = 630;
                    }
                    else
                    {
                        template.Name = "Scabbard of Excalibur";
                        template.Model = 631;
                    }

                    break;
                }
                case eRealm.Midgard:
                {
                    if (relicType is eRelicType.Magic)
                    {
                        template.Name = "Horn of Valhalla";
                        template.Model = 635;
                    }
                    else
                    {
                        template.Name = "Thor's Hammer";
                        template.Model = 634;
                    }

                    break;
                }
                case eRealm.Hibernia:
                {
                    if (relicType is eRelicType.Magic)
                    {
                        template.Name = "Cauldron of Dagda";
                        template.Model = 632;
                    }
                    else
                    {
                        template.Name = "Lug's Spear of Lightning";
                        template.Model = 633;
                    }

                    break;
                }
                default:
                {
                    template.Name = "Unknown Relic";
                    template.Model = 633;
                    break;
                }
            }

            return template;
        }

        public class MiniTemp
        {
            public string Name;
            public ushort Model;
        }
    }
}
