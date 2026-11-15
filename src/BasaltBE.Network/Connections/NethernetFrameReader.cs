using System.Buffers;
using System.Security.Cryptography;
using BasaltBE.Network.Enums;
using BasaltBE.Network.Types;

namespace BasaltBE.Network.Connections;

internal sealed class NethernetFrameReader {
    private readonly int maximumPacketLength;
    private readonly int reliableFragmentLength;
    private readonly int unreliableFragmentLength;
    private byte[]? fragmentBuffer;
    private int fragmentLength;
    private int expectedFragment = -1;

    internal NethernetFrameReader(int maximumPacketLength, int reliableFragmentLength, int unreliableFragmentLength) {
        this.maximumPacketLength = maximumPacketLength;
        this.reliableFragmentLength = reliableFragmentLength;
        this.unreliableFragmentLength = unreliableFragmentLength;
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
        if (!reliable) return new TransportMessage(peer, DeliveryMode.Unreliable, payload.ToArray());

        if (expectedFragment >= 0 && remaining != expectedFragment - 1)
            throw new InvalidDataException("NetherNet fragment order is invalid.");
        if (payloadLength > maximumPacketLength - fragmentLength)
            throw new InvalidDataException("NetherNet packet exceeds the configured limit.");
        if (remaining == 0 && fragmentLength == 0)
            return new TransportMessage(peer, DeliveryMode.Reliable, payload.ToArray());

        int requiredLength = fragmentLength + payloadLength;
        if (fragmentBuffer is null || fragmentBuffer.Length < requiredLength) {
            int capacity = (int)Math.Min(maximumPacketLength,
                Math.Max(1L, Math.Max(requiredLength, fragmentBuffer is null ? 1L : (long)fragmentBuffer.Length * 2)));
            byte[] replacement = ArrayPool<byte>.Shared.Rent(capacity);
            if (fragmentBuffer is { } current) {
                current.AsSpan(0, fragmentLength).CopyTo(replacement);
                CryptographicOperations.ZeroMemory(current.AsSpan(0, fragmentLength));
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

        byte[] message = GC.AllocateUninitializedArray<byte>(fragmentLength);
        fragmentBuffer.AsSpan(0, fragmentLength).CopyTo(message);
        CryptographicOperations.ZeroMemory(fragmentBuffer.AsSpan(0, fragmentLength));
        ArrayPool<byte>.Shared.Return(fragmentBuffer);
        fragmentBuffer = null;
        fragmentLength = 0;
        expectedFragment = -1;
        return new TransportMessage(peer, DeliveryMode.Reliable, message);
    }

    internal void Clear() {
        if (fragmentBuffer is not null) {
            CryptographicOperations.ZeroMemory(fragmentBuffer.AsSpan(0, fragmentLength));
            ArrayPool<byte>.Shared.Return(fragmentBuffer);
            fragmentBuffer = null;
        }
        fragmentLength = 0;
        expectedFragment = -1;
    }
}
