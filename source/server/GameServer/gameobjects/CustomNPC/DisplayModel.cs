using System.Collections.Generic;
using DOL.AI;
using DOL.Database;

namespace DOL.GS
{
    public class DisplayModel : GameNPC
    {
        private GamePlayer m_displayedPlayer;

        public DisplayModel(GamePlayer player, DbInventoryItem item)
        {
            m_displayedPlayer = player;
            //player model contains 5 bits of extra data that causes issues if used
            //for an NPC model. we do this to drop the first 5 bits and fill w/ 0s
            ushort tmpModel =  (ushort) (player.Model << 5);
            tmpModel = (ushort) (tmpModel >> 5);

            //Fill the object variables
            this.Level = player.Level;
            this.Realm = player.Realm;
            this.Model = tmpModel;
            //mob.Model = 8;
            this.Name = player.Name + "'s Reflection";
            this.MaxSpeedBase = 200;
            this.GuildName = "A Faded You";
            this.Size = 50;
            
            var template = new GameNpcInventoryTemplate();
            foreach (var invItem in player.Inventory.EquippedItems)
            {
                template.AddNPCEquipment((eInventorySlot)invItem.Item_Type, invItem.Model, invItem.Color, invItem.Effect, invItem.Extension);
            }

            if (item != null)
            {
                if(template.GetItem((eInventorySlot)item.Item_Type) != null)
                    template.RemoveNPCEquipment((eInventorySlot)item.Item_Type);
                template.AddNPCEquipment((eInventorySlot)item.Item_Type, item.Model, item.Color, item.Effect, item.Extension);
            }
            
            this.Inventory = template.CloseTemplate();
        }

        /// <summary>
        /// Owner 2026-11-19: a plain body with nothing worn, for the Master of Forms to show a model id of the client's
        /// monsters.csv. Like the reflection it is for its viewer only and goes after two minutes.
        /// </summary>
        public DisplayModel(GamePlayer viewer, ushort model, string name)
        {
            m_displayedPlayer = viewer;
            Level = viewer.Level;
            Realm = viewer.Realm;
            Model = model;
            Name = name;
            MaxSpeedBase = 0;
            GuildName = "A Model";
            Size = 50;
        }

        public override ABrain SetOwnBrain(ABrain brain)
        {
            // Every created NPC receives a default brain trough this method.
            return null;
        }

        /// <summary>
        /// The preview stands 50 units to the side of <paramref name="anchor"/> (a quarter turn from where it looks, whatever its
        /// heading: owner 2026-11-19, with a fixed offset it showed behind the Midgard and Hibernia masters), looking the way it looks;
        /// false if the region refused it.
        /// </summary>
        public bool PlaceBeside(GameNPC anchor)
        {
            Point2D side = anchor.GetPointFromHeading((ushort)((anchor.Heading + 1024) & 0xFFF), 50);
            X = side.X;
            Y = side.Y;
            Z = anchor.Z;
            Heading = anchor.Heading;
            CurrentRegion = anchor.CurrentRegion;
            return AddToWorld();
        }

        /// <summary>
        /// A weapon is shown drawn and in combat (owner 2026-11-15); the viewer is sent the new equipment and the NPC again.
        /// </summary>
        public void ShowDrawn(DbInventoryItem item)
        {
            SwitchWeapon(item.Hand == 1 ? eActiveWeaponSlot.TwoHanded : item.Item_Type == Slot.RANGED ? eActiveWeaponSlot.Distance : eActiveWeaponSlot.Standard);
            TargetObject = this;
            attackComponent.AttackState = true;
            m_displayedPlayer.Out.SendLivingEquipmentUpdate(this);
            ClientService.UpdateNpcForPlayer(m_displayedPlayer, this);
        }

        public override bool Interact(GamePlayer player)
        {
            player.Out.SendLivingEquipmentUpdate(this);
            return true;
        }

        /// <summary>The preview shows for two minutes, then goes (owner 2026-11-15).</summary>
        public const int LifetimeMilliseconds = 120 * 1000;

        private const string PreviewProperty = "ReskinPreview";
        private const string PromptsProperty = "ReskinPrompts";

        /// <summary>
        /// Owner 2026-11-16: the line that offers to [confirm ...] shows once for an item handed to a reskin NPC, not at every
        /// preview. True the first time <paramref name="prompt"/> is asked for since <see cref="ForgetPrompts"/>.
        /// </summary>
        public static bool FirstPrompt(GamePlayer player, string prompt)
        {
            var shown = player.TempProperties.GetProperty<HashSet<string>>(PromptsProperty);
            if (shown == null)
            {
                shown = new HashSet<string>();
                player.TempProperties.SetProperty(PromptsProperty, shown);
            }
            return shown.Add(prompt);
        }

        /// <summary>A new item is handed over: the prompts show again.</summary>
        public static void ForgetPrompts(GamePlayer player) => player.TempProperties.RemoveProperty(PromptsProperty);

        /// <summary>
        /// A copy of an item to show with another model or effect. Clone() keeps the template of the item, and Model and Effect are
        /// written to that template, so changing them on a plain clone changed the real item before the player confirmed.
        /// </summary>
        public static DbInventoryItem PreviewCopy(DbInventoryItem item)
        {
            var copy = (DbInventoryItem) item.Clone();
            copy.Template = new DbItemUnique(item.Template);
            return copy;
        }

        /// <summary>
        /// The reflection is for its player only: it takes an object id from the region (the client ignores an object with id 0)
        /// but is not put in a zone, so nobody else is sent it.
        /// </summary>
        public override bool AddToWorld()
        {
            // One preview at a time: the one still on show goes before the next appears.
            m_displayedPlayer.TempProperties.GetProperty<DisplayModel>(PreviewProperty)?.RemoveFromWorld();

            // An NPC reports the position its movement component holds, which only this call copies from X, Y, Z (else 0, 0, 0).
            movementComponent.ForceUpdatePosition();

            if (CurrentRegion == null || !CurrentRegion.AddObject(this))
            {
                log.Warn($"RESKIN_PREVIEW_REFUSED player={m_displayedPlayer.Name} region={CurrentRegionID} regionFound={CurrentRegion != null}");
                return false;
            }

            m_displayedPlayer.TempProperties.SetProperty(PreviewProperty, this);
            ObjectState = eObjectState.Active;
            m_spawnTick = GameLoop.GameLoopTime + LifetimeMilliseconds;
            ClientService.CreateObjectForPlayer(m_displayedPlayer, this);
            log.Info($"RESKIN_PREVIEW player={m_displayedPlayer.Name} oid={ObjectID} model={Model} size={Size} region={CurrentRegionID} position={X},{Y},{Z} playerPosition={m_displayedPlayer.X},{m_displayedPlayer.Y},{m_displayedPlayer.Z} playerRegion={m_displayedPlayer.CurrentRegionID} canDetect={m_displayedPlayer.CanDetect(this)} visible={IsVisibleTo(m_displayedPlayer)} equipment={Inventory?.AllItems.Count ?? -1}");
            new ECSGameTimer(this, Expire, LifetimeMilliseconds);
            return true;
        }

        public override bool RemoveFromWorld()
        {
            if (ObjectState != eObjectState.Active)
                return false;

            ObjectState = eObjectState.Inactive;
            m_displayedPlayer.Out.SendObjectRemove(this);
            CurrentRegion.RemoveObject(this);
            return true;
        }

        private static int Expire(ECSGameTimer timer)
        {
            (timer.Owner as DisplayModel)?.RemoveFromWorld();
            return 0;
        }
    }
}
