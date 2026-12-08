using BasaltBE.Network.Enums;

namespace BasaltBE.Network.Types;

internal readonly record struct TransportMessage(
    TransportPeer Peer,
    DeliveryMode Delivery,
    ReadOnlyMemory<byte> Payload,
    byte[]? PooledBuffer = null);
