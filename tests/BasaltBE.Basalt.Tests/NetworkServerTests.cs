using System.IO.Compression;
using Basalt.Binary;
using BasaltBE.Basalt.Crafting;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Network;
using BasaltBE.Basalt.Network.Events;
using BasaltBE.Basalt.Properties;
using BasaltBE.Network.Enums;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;
using Xunit;

namespace BasaltBE.Basalt.Tests;

public sealed class NetworkServerTests {
    [Fact]
    public void SerializesDefaultCraftingDataPacket() {
        using BasaltBE.Basalt.Server server = new(new ServerProperties(), new ServerIdentityStub());
        using BinaryStream body = BinaryStream.Rent(4 * 1024 * 1024);
        BinaryWriter writer = body.GetWriter();
        CraftingPalette.Packet.Serialize(ref writer);
        Assert.True(body.Offset > 256 * 1024);

        server.Network.SerializedPackets.Serialize(CraftingPalette.Packet);

        Assert.True(server.Network.SerializedPackets.Get<CraftingDataPacket>().Length > 0);
    }

    [Fact]
    public void OnMessageDoesNotEmitPlayerPacketsBeforeLogin() {
        using BasaltBE.Basalt.Server server = new(new ServerProperties(), new ServerIdentityStub());
        NetworkManager network = server.Network;
        NetworkPeer peer = new(1);
        network.OnMessage(new NetworkEvent(NetworkEventType.Connected, peer, DeliveryMode.Reliable, ReadOnlyMemory<byte>.Empty));
        Player? receivedPlayer = null;
        ClientCacheStatusPacket? receivedPacket = null;
        network.Events.Subscribe(PacketEvents.ClientCacheStatus, (peer, player, packet) => {
            receivedPlayer = player;
            receivedPacket = packet;
        });

        network.OnMessage(new NetworkEvent(NetworkEventType.Payload, peer, DeliveryMode.Reliable, new byte[] { 3, 0x81, 1, 1 }));

        Assert.Null(receivedPlayer);
        Assert.Null(receivedPacket);
    }

    [Fact]
    public void OnMessagePreservesDecompressedBatchWhenOutputGrows() {
        using BasaltBE.Basalt.Server server = new(new ServerProperties(), new ServerIdentityStub());
        NetworkManager network = server.Network;
        NetworkPeer peer = new(1);
        byte[] expected = new byte[8192];
        Array.Fill(expected, (byte)'A');
        server.Generators.Register<Worlds.VoidGenerator>("void");
        server.Generators.SetDefault("void");
        var world = server.CreateWorld("test", world => world.CreateDimension("minecraft:overworld"));
        Player player = new(network, world, world.GetDimension("minecraft:overworld")!, peer,
            "test", "123", Guid.Empty, 0, string.Empty, []);
        network.AddPlayer(player);
        byte[]? received = null;
        network.Events.Subscribe(new PacketEvent<LargePacket>(), (_, _, packet) => received = packet.Data);

        using BinaryStream packetStream = BinaryStream.Rent(expected.Length + 8);
        BinaryWriter packetWriter = packetStream.GetWriter();
        packetWriter.WriteVarUInt(201);
        packetWriter.WriteBytes(expected);
        int packetLength = packetStream.Offset;

        using BinaryStream batchStream = BinaryStream.Rent(packetLength + 5);
        BinaryWriter batchWriter = batchStream.GetWriter();
        batchWriter.WriteVarUInt((uint)packetLength);
        batchWriter.WriteBytes(packetStream.Buffer.Span[..packetLength]);

        using MemoryStream compressedStream = new();
        using (DeflateStream deflater = new(compressedStream, CompressionLevel.Fastest, true))
            deflater.Write(batchStream.Buffer.Span[..batchStream.Offset]);
        byte[] compressed = compressedStream.ToArray();
        byte[] payload = new byte[compressed.Length + 1];
        payload[0] = (byte)PacketCompressionAlgorithm.ZLib;
        compressed.CopyTo(payload, 1);

        network.OnMessage(new NetworkEvent(NetworkEventType.Payload, peer, DeliveryMode.Reliable, payload));

        Assert.Equal(expected, received);
    }

    [Fact]
    public void CompressionDefaultsToSnappyAndSupportsZLibAndNone() {
        byte[] data = new byte[4096];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)(i % 13);
        LargePacket packet = new() { Data = data };

        using (BasaltBE.Basalt.Server snappyServer = new(new ServerProperties(), new ServerIdentityStub())) {
            Assert.Equal(PacketCompressionAlgorithm.Snappy, snappyServer.Network.CompressionAlgorithm);
            byte[] prepared = snappyServer.Network.PreparePacket(packet);
            Assert.Equal((byte)PacketCompressionAlgorithm.Snappy, prepared[0]);
            Assert.True(prepared.Length < data.Length);
            byte[] decoded = Snappier.Snappy.DecompressToArray(prepared.AsSpan(1));
            Assert.True(decoded.Length > data.Length);
        }

        using (BasaltBE.Basalt.Server zlibServer = new(new ServerProperties { Compression = "zlib" }, new ServerIdentityStub())) {
            Assert.Equal(PacketCompressionAlgorithm.ZLib, zlibServer.Network.CompressionAlgorithm);
            byte[] prepared = zlibServer.Network.PreparePacket(packet);
            Assert.Equal((byte)PacketCompressionAlgorithm.ZLib, prepared[0]);
            Assert.True(prepared.Length < data.Length);
            using MemoryStream ms = new(prepared, 1, prepared.Length - 1);
            using DeflateStream ds = new(ms, CompressionMode.Decompress);
            using MemoryStream output = new();
            ds.CopyTo(output);
            Assert.True(output.Length > data.Length);
        }

        using (BasaltBE.Basalt.Server noneServer = new(new ServerProperties { Compression = "none" }, new ServerIdentityStub())) {
            Assert.Equal(PacketCompressionAlgorithm.None, noneServer.Network.CompressionAlgorithm);
            byte[] prepared = noneServer.Network.PreparePacket(packet);
            Assert.Equal(unchecked((byte)PacketCompressionAlgorithm.None), prepared[0]);
            Assert.True(prepared.Length > data.Length);
        }
    }

    [Fact]
    public void OnMessageDecompressesSnappyBatch() {
        using BasaltBE.Basalt.Server server = new(new ServerProperties(), new ServerIdentityStub());
        NetworkManager network = server.Network;
        NetworkPeer peer = new(1);
        byte[] expected = new byte[8192];
        for (int i = 0; i < expected.Length; i++) expected[i] = (byte)(i % 29);
        server.Generators.Register<Worlds.VoidGenerator>("void");
        server.Generators.SetDefault("void");
        var world = server.CreateWorld("test", world => world.CreateDimension("minecraft:overworld"));
        Player player = new(network, world, world.GetDimension("minecraft:overworld")!, peer,
            "test", "123", Guid.Empty, 0, string.Empty, []);
        network.AddPlayer(player);
        byte[]? received = null;
        network.Events.Subscribe(new PacketEvent<LargePacket>(), (_, _, packet) => received = packet.Data);

        using BinaryStream packetStream = BinaryStream.Rent(expected.Length + 8);
        BinaryWriter packetWriter = packetStream.GetWriter();
        packetWriter.WriteVarUInt(201);
        packetWriter.WriteBytes(expected);
        int packetLength = packetStream.Offset;

        using BinaryStream batchStream = BinaryStream.Rent(packetLength + 5);
        BinaryWriter batchWriter = batchStream.GetWriter();
        batchWriter.WriteVarUInt((uint)packetLength);
        batchWriter.WriteBytes(packetStream.Buffer.Span[..packetLength]);

        byte[] compressed = Snappier.Snappy.CompressToArray(batchStream.Buffer.Span[..batchStream.Offset]);
        byte[] payload = new byte[compressed.Length + 1];
        payload[0] = (byte)PacketCompressionAlgorithm.Snappy;
        compressed.CopyTo(payload, 1);

        network.OnMessage(new NetworkEvent(NetworkEventType.Payload, peer, DeliveryMode.Reliable, payload));

        Assert.Equal(expected, received);
    }
    private sealed class ServerIdentityStub : IServerIdentity {
        public string AddAssertion(string answerSdp) => answerSdp;
        public void Dispose() { }
    }

    [PacketId(201)]
    private sealed class LargePacket : DataPacket {
        public byte[] Data = [];

        public override void Serialize(ref BinaryWriter writer) => writer.WriteBytes(Data);

        public override void Deserialize(ref BinaryReader reader) => Data = reader.ReadBytes(reader.Remaining).ToArray();
    }
}
