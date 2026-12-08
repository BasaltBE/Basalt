using BasaltBE.Network.Enums;
using BasaltBE.Network.Packets;
using Xunit;

namespace BasaltBE.Basalt.Tests;

public sealed class DiscoveryPacketTests {
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void EncodeAndDecodePreservePacketFields(ushort rawType) {
        DiscoveryPacketType type = (DiscoveryPacketType)rawType;
        byte[] data = type == DiscoveryPacketType.Request ? [] : [0, 1, 2, 0xFE, 0xFF];
        DiscoveryPacket packet = new(type, 0x1020304050607080, 0x8877665544332211, data);

        DiscoveryPacket decoded = Assert.IsType<DiscoveryPacket>(DiscoveryPacket.Decode(packet.Encode()));

        Assert.Equal(packet.Type, decoded.Type);
        Assert.Equal(packet.SenderId, decoded.SenderId);
        Assert.Equal(type == DiscoveryPacketType.Message ? packet.RecipientId : 0, decoded.RecipientId);
        Assert.Equal(packet.Data, decoded.Data);
    }

    [Fact]
    public void DecodeRejectsModifiedDatagram() {
        byte[] datagram = new DiscoveryPacket(DiscoveryPacketType.Message, 1, 2, [3, 4, 5]).Encode();
        datagram[^1] ^= 1;

        Assert.Null(DiscoveryPacket.Decode(datagram));
    }

    [Fact]
    public void DecodeRejectsDatagramForDifferentApplicationId() {
        const ulong applicationId = 0x1020304050607080;
        byte[] datagram = new DiscoveryPacket(DiscoveryPacketType.Message, 1, 2, [3, 4, 5]).Encode(applicationId);

        Assert.Null(DiscoveryPacket.Decode(datagram, applicationId ^ 1));
    }
}
