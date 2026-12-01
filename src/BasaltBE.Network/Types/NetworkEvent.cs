using BasaltBE.Network.Enums;

namespace BasaltBE.Network.Types;

public readonly record struct NetworkEvent(
    NetworkEventType Type,
    NetworkPeer Peer,
    DeliveryMode Delivery,
    ReadOnlyMemory<byte> Payload) {
    internal byte[]? PooledBuffer { get; init; }
}
