using BasaltBE.Basalt.Entities;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Packets;

namespace BasaltBE.Basalt.Network.Handlers;

internal sealed class ServerboundDataStoreHandler {
    public void Handle(NetworkPeer peer, Player? player, ServerboundDataStorePacket packet) {
        if (player is null || player.Disposed || !player.Spawned) return;
        player.HandleDataStoreUpdate(packet.Update);
    }
}
