using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;

namespace BasaltBE.Basalt.Network.Handlers;

internal sealed class VirtualContainerCloseHandler {
    public void Handle(NetworkPeer peer, Player? player, VirtualContainerClosePacket packet) {
        if (player is null) throw new InvalidDataException("Virtual container close arrived before player login.");
        if (player.Disposed || packet.Kind != VirtualContainerCloseKind.Closed || packet.SessionId == 0) return;

        lock (player.Sync) {
            if (packet.SessionId == player.VirtualContainerSessionId && player.OpenedContainer is VirtualContainer container) {
                container.Close(player, serverInitiated: false);
            } else if (packet.SessionId == player.ClosingVirtualContainerSessionId) {
                player.ClosingVirtualContainerSessionId = 0;
                player.SendPacket(new VirtualContainerClosePacket {
                    SessionId = packet.SessionId,
                    Kind = VirtualContainerCloseKind.Confirmed,
                    Cause = VirtualContainerCloseCause.Unknown
                });
            }
        }
    }
}
