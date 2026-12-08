using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Basalt.Warmup;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Packets;

namespace BasaltBE.Basalt.Network.Handlers;

[Warmup]
internal sealed class ContainerCloseHandler {
    public void Handle(NetworkPeer peer, Player? player, ContainerClosePacket packet) {
        if (player is null) throw new InvalidDataException("Container close arrived before player login.");
        if (player.Disposed) return;

        Container? opened;
        lock (player.Sync)
            opened = player.OpenedContainer;

        if (opened is not null and not VirtualContainer && packet.ContainerId == unchecked((byte)(sbyte)opened.ContainerId)) {
            opened.Close(player, serverInitiated: false);
        }
    }
}
