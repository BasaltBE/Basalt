using System.Runtime.InteropServices;
using BasaltBE.Network.Connections;
using BasaltBE.Network.Enums;
using BasaltBE.Network.Types;
using Xunit;

namespace BasaltBE.Basalt.Tests;

public sealed class NethernetFrameReaderTests {
    private static readonly TransportPeer Peer = new(3, 5);

    [Fact]
    public void ReadsSingleReliableAndUnreliableFramesIntoOwnedPayloads() {
        NethernetFrameReader reader = new(32, 8, 32);
        byte[] reliableFrame = [0, 1, 2, 3];
        byte[] unreliableFrame = [0, 4, 5, 6];

        TransportMessage reliable = Assert.IsType<TransportMessage>(reader.Read(reliableFrame, true, Peer));
        TransportMessage unreliable = Assert.IsType<TransportMessage>(reader.Read(unreliableFrame, false, Peer));

        Assert.Equal(DeliveryMode.Reliable, reliable.Delivery);
        Assert.Equal(DeliveryMode.Unreliable, unreliable.Delivery);
        Assert.True(MemoryMarshal.TryGetArray(reliable.Payload, out ArraySegment<byte> reliableSegment));
        Assert.True(MemoryMarshal.TryGetArray(unreliable.Payload, out ArraySegment<byte> unreliableSegment));
        Assert.NotSame(reliableFrame, reliableSegment.Array);
        Assert.NotSame(unreliableFrame, unreliableSegment.Array);
        Assert.Equal(new byte[] { 1, 2, 3 }, reliable.Payload.ToArray());
        Assert.Equal(new byte[] { 4, 5, 6 }, unreliable.Payload.ToArray());

        Array.Fill(reliableFrame, (byte)0);
        Array.Fill(unreliableFrame, (byte)0);
        Assert.Equal(new byte[] { 1, 2, 3 }, reliable.Payload.ToArray());
        Assert.Equal(new byte[] { 4, 5, 6 }, unreliable.Payload.ToArray());
    }

    [Fact]
    public void ReadsEmptyReliableAndUnreliablePayloads() {
        NethernetFrameReader reader = new(32, 8, 32);

        TransportMessage reliable = Assert.IsType<TransportMessage>(reader.Read([0], true, Peer));
        TransportMessage unreliable = Assert.IsType<TransportMessage>(reader.Read([0], false, Peer));

        Assert.Equal(DeliveryMode.Reliable, reliable.Delivery);
        Assert.Equal(DeliveryMode.Unreliable, unreliable.Delivery);
        Assert.Empty(reliable.Payload.ToArray());
        Assert.Empty(unreliable.Payload.ToArray());
    }

    [Fact]
    public void ReadsMessageAtConfiguredMaximumLength() {
        NethernetFrameReader reader = new(6, 4, 6);

        Assert.Null(reader.Read([1, 1, 2, 3, 4], true, Peer));
        TransportMessage message = Assert.IsType<TransportMessage>(reader.Read([0, 5, 6], true, Peer));

        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, message.Payload.ToArray());
    }

    [Fact]
    public void ReassemblesReliableFragmentsAndResetsForNextMessage() {
        NethernetFrameReader reader = new(32, 4, 32);

        Assert.Null(reader.Read([1, 1, 2, 3, 4], true, Peer));
        TransportMessage message = Assert.IsType<TransportMessage>(reader.Read([0, 5, 6], true, Peer));
        TransportMessage nextMessage = Assert.IsType<TransportMessage>(reader.Read([0, 7], true, Peer));

        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, message.Payload.ToArray());
        Assert.Equal(new byte[] { 7 }, nextMessage.Payload.ToArray());
    }

    [Fact]
    public void RejectsOutOfOrderFragmentsAndClearsPendingState() {
        NethernetFrameReader reader = new(32, 4, 32);
        Assert.Null(reader.Read([2, 1], true, Peer));

        Assert.Throws<InvalidDataException>(() => reader.Read([0, 2], true, Peer));

        reader.Clear();
        TransportMessage message = Assert.IsType<TransportMessage>(reader.Read([0, 3], true, Peer));
        Assert.Equal(new byte[] { 3 }, message.Payload.ToArray());
    }

    [Theory]
    [InlineData(new byte[0], true)]
    [InlineData(new byte[] { 1, 1 }, false)]
    [InlineData(new byte[] { 0, 1, 2, 3, 4 }, true)]
    public void RejectsInvalidFrames(byte[] frame, bool reliable) {
        NethernetFrameReader reader = new(8, 3, 8);

        Assert.Throws<InvalidDataException>(() => reader.Read(frame, reliable, Peer));
    }

    [Fact]
    public void RejectsMessageLargerThanConfiguredLimit() {
        NethernetFrameReader reader = new(5, 4, 8);

        Assert.Null(reader.Read([1, 1, 2, 3], true, Peer));
        Assert.Throws<InvalidDataException>(() => reader.Read([0, 4, 5, 6], true, Peer));
    }
}
