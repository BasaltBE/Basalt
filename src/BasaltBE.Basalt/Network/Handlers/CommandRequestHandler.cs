using BasaltBE.Basalt.Entities;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Packets;

namespace BasaltBE.Basalt.Network.Handlers;

internal sealed class CommandRequestHandler {
    public void Handle(NetworkPeer peer, Player? player, CommandRequestPacket packet) {
        if (player is null || player.Disposed || !player.Spawned) return;
        player.Network.Server.Commands.Enqueue(player, packet.Command, packet.Origin);
    }
}
