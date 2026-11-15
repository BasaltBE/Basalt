using System.Net;
using System.Net.Sockets;
using BasaltBE.Network.Discovery;
using BasaltBE.Network.Enums;
using BasaltBE.Network.Packets;
using BasaltBE.Network.Types;
using Xunit;

namespace BasaltBE.Basalt.Tests;

public sealed class LanDiscoveryTests {
    [Fact]
    public async Task RespondsToDiscoveryRequestWithEncodedAdvertisement() {
        int port;
        using (Socket reservation = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)) {
            reservation.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            port = ((IPEndPoint)reservation.LocalEndPoint!).Port;
        }
        const ulong networkId = 0x1122334455667788;
        ServerAdvertisement advertisement = new() {
            Name = "LAN test",
            Protocol = 1,
            Version = "1.0",
            Level = "test",
            MaxPlayers = 4
        };
        NetworkServerOptions options = new() {
            Advertisement = advertisement,
            HttpAddress = new IPEndPoint(IPAddress.Loopback, 0),
            DiscoveryAddress = new IPEndPoint(IPAddress.Loopback, port),
            NetworkId = networkId
        };

        await using LanDiscovery discovery = new(options, new TestIdentity(), networkId,
            static (_, _) => ValueTask.CompletedTask);
        using Socket client = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));
        IPEndPoint endpoint = new(IPAddress.Loopback, port);
        byte[] request = new DiscoveryPacket(DiscoveryPacketType.Request, 1, 0, []).Encode(options.ApplicationId);
        await client.SendToAsync(request, SocketFlags.None, endpoint, timeout.Token);

        byte[] response = new byte[DiscoveryPacket.MaximumDatagramLength];
        SocketReceiveFromResult received = await client.ReceiveFromAsync(response, SocketFlags.None,
            new IPEndPoint(IPAddress.Any, 0), timeout.Token);
        DiscoveryPacket packet = Assert.IsType<DiscoveryPacket>(
            DiscoveryPacket.Decode(response.AsSpan(0, received.ReceivedBytes), options.ApplicationId));

        Assert.Equal(DiscoveryPacketType.Response, packet.Type);
        Assert.Equal(networkId, packet.SenderId);
        Assert.Equal(advertisement.Encode(), packet.Data);
    }

    private sealed class TestIdentity : IServerIdentity {
        public string AddAssertion(string answerSdp) => answerSdp;
        public void Dispose() { }
    }
}
