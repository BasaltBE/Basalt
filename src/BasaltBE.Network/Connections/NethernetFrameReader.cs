using System.Buffers;
using BasaltBE.Network.Enums;
using BasaltBE.Network.Types;

namespace BasaltBE.Network.Connections;

internal sealed class NethernetFrameReader {
    private const int InitialHintCap = 64 * 1024;

    private readonly int maximumPacketLength;
    private readonly int reliableFragmentLength;
    private readonly int unreliableFragmentLength;
    private readonly bool poolPayloads;
    private byte[]? fragmentBuffer;
    private int fragmentLength;
    private int expectedFragment = -1;

    internal NethernetFrameReader(
        int maximumPacketLength,
        int reliableFragmentLength,
        int unreliableFragmentLength,
        bool poolPayloads = false
    ) {
        this.maximumPacketLength = maximumPacketLength;
        this.reliableFragmentLength = reliableFragmentLength;
        this.unreliableFragmentLength = unreliableFragmentLength;
        this.poolPayloads = poolPayloads;
    }

    internal TransportMessage? Read(ReadOnlySpan<byte> frame, bool reliable, TransportPeer peer) {
        if (frame.Length == 0) throw new InvalidDataException("NetherNet frame is empty.");

        int remaining = frame[0];
        int payloadLength = frame.Length - 1;
        int fragmentLimit = reliable ? reliableFragmentLength : unreliableFragmentLength;
        if (payloadLength > fragmentLimit || payloadLength > maximumPacketLength)
            throw new InvalidDataException("NetherNet frame exceeds the configured packet limit.");
        if (!reliable && remaining != 0)
            throw new InvalidDataException("Unreliable messages cannot be fragmented.");

        ReadOnlySpan<byte> payload = frame[1..];
        if (!reliable)
            return CreateSingleFrameMessage(peer, DeliveryMode.Unreliable, payload);

        if (expectedFragment >= 0 && remaining != expectedFragment - 1)
            throw new InvalidDataException("NetherNet fragment order is invalid.");
        if (payloadLength > maximumPacketLength - fragmentLength)
            throw new InvalidDataException("NetherNet packet exceeds the configured limit.");
        if (remaining == 0 && fragmentLength == 0)
            return CreateSingleFrameMessage(peer, DeliveryMode.Reliable, payload);

        int requiredLength = fragmentLength + payloadLength;
        if (fragmentBuffer is null || fragmentBuffer.Length < requiredLength) {
            long hinted = fragmentBuffer is null
                ? Math.Min(InitialHintCap, (long)(remaining + 1) * payloadLength)
                : (long)fragmentBuffer.Length * 2;
            int capacity = (int)Math.Min(maximumPacketLength, Math.Max(1L, Math.Max(requiredLength, hinted)));
            byte[] replacement = ArrayPool<byte>.Shared.Rent(capacity);
            if (fragmentBuffer is { } current) {
                current.AsSpan(0, fragmentLength).CopyTo(replacement);
                ArrayPool<byte>.Shared.Return(current);
            }
            fragmentBuffer = replacement;
        }

        payload.CopyTo(fragmentBuffer.AsSpan(fragmentLength));
        fragmentLength += payloadLength;
        if (remaining != 0) {
            expectedFragment = remaining;
            return null;
        }

        byte[] completedBuffer = fragmentBuffer;
        int completedLength = fragmentLength;
        fragmentBuffer = null;
        fragmentLength = 0;
        expectedFragment = -1;

        if (poolPayloads)
            return new TransportMessage(peer, DeliveryMode.Reliable, completedBuffer.AsMemory(0, completedLength), completedBuffer);

        byte[] message = GC.AllocateUninitializedArray<byte>(completedLength);
        completedBuffer.AsSpan(0, completedLength).CopyTo(message);
        ArrayPool<byte>.Shared.Return(completedBuffer);
        return new TransportMessage(peer, DeliveryMode.Reliable, message);
    }

    internal void Clear() {
        if (fragmentBuffer is not null) {
            ArrayPool<byte>.Shared.Return(fragmentBuffer);
            fragmentBuffer = null;
        }
        fragmentLength = 0;
        expectedFragment = -1;
    }

    private TransportMessage CreateSingleFrameMessage(TransportPeer peer, DeliveryMode delivery, ReadOnlySpan<byte> payload) {
        if (payload.IsEmpty)
            return new TransportMessage(peer, delivery, ReadOnlyMemory<byte>.Empty);

        if (poolPayloads) {
            byte[] rented = ArrayPool<byte>.Shared.Rent(payload.Length);
            payload.CopyTo(rented);
            return new TransportMessage(peer, delivery, rented.AsMemory(0, payload.Length), rented);
        }

        byte[] copy = GC.AllocateUninitializedArray<byte>(payload.Length);
        payload.CopyTo(copy);
        return new TransportMessage(peer, delivery, copy);
    }
}
