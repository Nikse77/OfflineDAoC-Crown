namespace DOL.GS.PacketHandler.Client.v168
{
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.ObjectInteractRequest, "Handles Client Interact Request", eClientStatus.PlayerInGame)]
    public class ObjectInteractRequestHandler : PacketHandler
    {
        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            // TODO: Utilize these client-sent coordinates to possibly check for exploits which are spoofing position packets but not spoofing them everywhere.
            uint playerX = packet.ReadInt();
            uint playerY = packet.ReadInt();
            int sessionId = packet.ReadShort();
            ushort targetId = packet.ReadShort();
            GamePlayer player = client.Player;
            Region region = player.CurrentRegion;

            if (region == null)
                return;

            GameObject targeObject = region.GetObject(targetId);

            // Beyond the client radius the object is gone. Between the gameplay
            // and client radius it stays visible but cannot be used.
            if (targeObject == null || !player.IsWithinRadius(targeObject, WorldMgr.ClientVisibilityDistance))
                player.Out.SendObjectDelete(targetId);
            else if (player.IsWithinRadius(targeObject, WorldMgr.VISIBILITY_DISTANCE))
                targeObject.Interact(player);

            return;
        }
    }
}
