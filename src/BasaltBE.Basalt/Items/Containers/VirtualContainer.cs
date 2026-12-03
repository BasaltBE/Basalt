using System.Text;
using BasaltBE.Basalt.Entities;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Items.Containers;

public sealed class VirtualContainer : Container {
    private static long nextSessionId;
    public readonly string Title;

    public VirtualContainer(int size, string title) : base(
        size is >= 1 and <= 54 ? size : throw new ArgumentOutOfRangeException(nameof(size)),
        ContainerId.First, ContainerEnumName.VirtualContainer, ContainerType.VirtualContainer
    ) {
        ArgumentNullException.ThrowIfNull(title);
        if (Encoding.UTF8.GetByteCount(title) > 256)
            throw new ArgumentOutOfRangeException(nameof(title), "The title must fit in 256 UTF-8 bytes.");

        Title = title;
    }

    protected override void SendOpen(Player player) {
        ulong sessionId = unchecked((ulong)Interlocked.Increment(ref nextSessionId));
        NetworkItemStackDescriptor[] slots = new NetworkItemStackDescriptor[ContainerSize];
        for (int i = 0; i < slots.Length; i++)
            slots[i] = GetItem(i)?.ToNetworkStackDescriptor() ?? new NetworkItemStackDescriptor();

        player.VirtualContainerSessionId = sessionId;
        player.SendPacket(new VirtualContainerOpenPacket {
            ContainerId = (byte)ContainerId,
            SessionId = sessionId,
            Title = Title,
            Slots = slots
        });
    }

    protected override void SendClose(Player player, bool serverInitiated) {
        ulong sessionId = player.VirtualContainerSessionId;
        player.VirtualContainerSessionId = 0;
        if (sessionId == 0 || !Volatile.Read(ref player.NetworkConnected)) return;

        if (serverInitiated) player.ClosingVirtualContainerSessionId = sessionId;
        player.SendPacket(new VirtualContainerClosePacket {
            SessionId = sessionId,
            Kind = serverInitiated ? VirtualContainerCloseKind.Request : VirtualContainerCloseKind.Confirmed,
            Cause = serverInitiated ? VirtualContainerCloseCause.ServerRequested : VirtualContainerCloseCause.Unknown
        });
    }
}
