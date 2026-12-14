namespace DOL.GS.PacketHandler.Client.v168
{
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.PlayerTarget, "Handle Player Target Change.", eClientStatus.PlayerInGame)]
    public class PlayerTargetHandler : PacketHandler
    {
        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            ushort targetId = packet.ReadShort();
            ushort flags = packet.ReadShort();

            /*
             * 0x8000 = 'examine' bit
             * 0x4000 = LOS1 bit; is 0 if no LOS
             * 0x2000 = LOS2 bit; is 0 if no LOS
             * 0x0001 = players attack mode bit (not targets!)
             */

            ChangeTarget(client.Player, targetId, (flags & (0x4000 | 0x2000)) != 0, (flags & 0x8000) != 0);
        }

        /// <summary>
        /// Owner 2026-12-14: the examine lines of a target, or the single "You target [...]" line when it has none. Pure.
        /// </summary>
        public static System.Collections.IList WithTargetFallback(System.Collections.IList messages, System.Func<string> youTarget)
        {
            if (messages != null && messages.Count > 0)
                return messages;
            return new System.Collections.ArrayList(1) { youTarget() };
        }

        private static void ChangeTarget(GamePlayer actionSource, ushort newTargetId, bool targetInView, bool examineTarget)
        {
            GameObject target = actionSource.CurrentRegion.GetObject(newTargetId);

            // The target stays valid up to the client-visible radius. Attacks,
            // spells and abilities still enforce their own gameplay ranges.
            if (newTargetId > 0 && !actionSource.IsWithinRadius(target, WorldMgr.ClientVisibilityDistance))
            {
                actionSource.Out.SendObjectDelete(newTargetId);
                target = null;
            }

            actionSource.TargetObject = target;
            actionSource.TargetInView = targetInView;

            if (target != null)
            {
                // Send target message text only if 'examine' bit is set.
                if (examineTarget)
                {
                    // Owner 2026-12-14: "You target [...]" only when the object has no examine line of its own.
                    GameObject examined = target;
                    System.Collections.IList messages = WithTargetFallback(examined.GetExamineMessages(actionSource),
                        () => DOL.Language.LanguageMgr.GetTranslation(actionSource.Client.Account.Language,
                            "GameObject.GetExamineMessages.YouTarget", examined.GetName(0, false)));
                    foreach (string message in messages)
                        actionSource.Out.SendMessage(message, eChatType.CT_Missed, eChatLoc.CL_SystemWindow);
                }

                // No LOS message. Not sure which bit to use so use both.
                if (!targetInView)
                    actionSource.Out.SendMessage("Target is not in view.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (target is not GamePlayer)
                    ClientService.UpdateObjectForPlayer(actionSource, target);

                // Unstealth if anything is targeted while we're in combat mode. Exclude archers as they should be allowed to change target without losing stealth.
                if (actionSource.ActiveWeaponSlot is not eActiveWeaponSlot.Distance && actionSource.IsAttacking && actionSource.IsStealthed)
                    actionSource.Stealth(false);
            }

            if (actionSource.IsPraying)
            {
                if (target is not GameGravestone gravestone || !gravestone.InternalID.Equals(actionSource.InternalID))
                {
                    actionSource.Out.SendMessage("You are no longer targeting your grave. Your prayers fail.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    actionSource.PrayTimerStop();
                }
            }
        }
    }
}
