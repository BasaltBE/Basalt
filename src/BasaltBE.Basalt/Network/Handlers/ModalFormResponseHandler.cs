using BasaltBE.Basalt.Entities;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Packets;

namespace BasaltBE.Basalt.Network.Handlers;

internal sealed class ModalFormResponseHandler {
    public void Handle(NetworkPeer peer, Player? player, ModalFormResponsePacket packet) {
        if (player is null || player.Disposed || !player.Spawned) return;
        player.HandleFormResponse(packet);
    }
}
