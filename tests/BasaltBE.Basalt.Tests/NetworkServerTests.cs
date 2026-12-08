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

    [Fact]
    public void BroadcastSerializesPacketOnceAcrossRecipientsAndSkipsExcluded() {
        using BasaltBE.Basalt.Server server = new(new ServerProperties(), new ServerIdentityStub());
        server.Generators.Register<Worlds.VoidGenerator>("void");
        server.Generators.SetDefault("void");
        var world = server.CreateWorld("test", w => w.CreateDimension("minecraft:overworld"));
        var dimension = world.GetDimension("minecraft:overworld")!;

        Player first = new(server.Network, world, dimension, new NetworkPeer(1), "p1", "1", Guid.NewGuid(), 0, string.Empty, []) { Spawned = true };
        Player second = new(server.Network, world, dimension, new NetworkPeer(2), "p2", "2", Guid.NewGuid(), 0, string.Empty, []) { Spawned = true };
        Player third = new(server.Network, world, dimension, new NetworkPeer(3), "p3", "3", Guid.NewGuid(), 0, string.Empty, []) { Spawned = true };
        server.Network.AddPlayer(first);
        server.Network.AddPlayer(second);
        server.Network.AddPlayer(third);
        dimension.AddChunkViewer(first, 0, 0);
        dimension.AddChunkViewer(second, 0, 0);
        dimension.AddChunkViewer(third, 0, 0);

        CountingPacket primary = new() { Value = 42 };
        CountingPacket secondary = new() { Value = 99 };
        dimension.Broadcast(primary, 0, 0, exclude: second, additionalPacket: secondary);

        Assert.Equal(1, primary.SerializeCalls);
        Assert.Equal(1, secondary.SerializeCalls);
        Assert.NotNull(first.OutgoingPackets);
        Assert.Null(second.OutgoingPackets);
        Assert.NotNull(third.OutgoingPackets);
        Assert.True(first.OutgoingPackets!.Reliable.Length > 0);
        Assert.Equal(first.OutgoingPackets.Reliable.WrittenMemory.ToArray(), third.OutgoingPackets!.Reliable.WrittenMemory.ToArray());

        CountingPacket positionPacket = new() { Value = 7 };
        dimension.Broadcast(positionPacket, new Protocol.Types.Vec3 { X = 0, Y = 0, Z = 0 }, exclude: first);
        Assert.Equal(1, positionPacket.SerializeCalls);
        Assert.NotNull(second.OutgoingPackets);
        Assert.True(second.OutgoingPackets!.Reliable.Length > 0);

        CountingPacket emptyChunkPacket = new() { Value = 1 };
        dimension.Broadcast(emptyChunkPacket, 10, 10);
        Assert.Equal(0, emptyChunkPacket.SerializeCalls);

        CountingPacket batchA = new() { Value = 11 };
        CountingPacket batchB = new() { Value = 22 };
        server.Network.Broadcast([batchA, batchB], [first, second, third], exclude: second);
        Assert.Equal(1, batchA.SerializeCalls);
        Assert.Equal(1, batchB.SerializeCalls);
    }

    [Fact]
    public void ChunkNetworkCacheInvalidatesOnBlockMutation() {
        var chunk = new Worlds.Dimensions.Chunks.Chunk(0, 0);
        var stone = Blocks.BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        chunk.SetPermutation(0, 0, 0, stone);
        long initialRevision = chunk.Revision;

        byte[] cached = [1, 2, 3, 4];
        chunk.CachedNetworkPacket = cached;
        chunk.CachedNetworkRevision = initialRevision;
        Assert.Same(cached, chunk.CachedNetworkPacket);

        var dirt = Blocks.BlockPalette.FindDefaultPermutation("minecraft:dirt")!;
        chunk.SetPermutation(0, 0, 0, dirt);
        Assert.Null(chunk.CachedNetworkPacket);
        Assert.NotEqual(initialRevision, chunk.Revision);
    }

    [Fact]
    public void FrameReaderPooledModeReturnsPooledBuffersForSingleAndFragmentedFrames() {
        var reader = new BasaltBE.Network.Connections.NethernetFrameReader(1024, 16, 16, poolPayloads: true);
        TransportPeer peer = new(1, 2);

        byte[] singleFrame = [0, 10, 20, 30, 40];
        var single = reader.Read(singleFrame, reliable: true, peer);
        Assert.True(single.HasValue);
        Assert.NotNull(single.Value.PooledBuffer);
        Assert.Equal(new byte[] { 10, 20, 30, 40 }, single.Value.Payload.ToArray());
        System.Buffers.ArrayPool<byte>.Shared.Return(single.Value.PooledBuffer!);

        byte[] unreliableFrame = [0, 55, 66];
        var unreliable = reader.Read(unreliableFrame, reliable: false, peer);
        Assert.True(unreliable.HasValue);
        Assert.NotNull(unreliable.Value.PooledBuffer);
        Assert.Equal(new byte[] { 55, 66 }, unreliable.Value.Payload.ToArray());
        System.Buffers.ArrayPool<byte>.Shared.Return(unreliable.Value.PooledBuffer!);

        Assert.Null(reader.Read([2, 1, 2, 3], reliable: true, peer));
        Assert.Null(reader.Read([1, 4, 5, 6], reliable: true, peer));
        var fragmented = reader.Read([0, 7, 8], reliable: true, peer);
        Assert.True(fragmented.HasValue);
        Assert.NotNull(fragmented.Value.PooledBuffer);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, fragmented.Value.Payload.ToArray());
        System.Buffers.ArrayPool<byte>.Shared.Return(fragmented.Value.PooledBuffer!);
    }

    [Fact]
    public void WorldEnqueueTakesOwnershipOfPooledInboundBuffer() {
        using BasaltBE.Basalt.Server server = new(new ServerProperties(), new ServerIdentityStub());
        server.Generators.Register<Worlds.VoidGenerator>("void");
        server.Generators.SetDefault("void");
        var world = server.CreateWorld("test", w => w.CreateDimension("minecraft:overworld"));
        var dimension = world.GetDimension("minecraft:overworld")!;
        NetworkPeer peer = new(10);
        Player player = new(server.Network, world, dimension, peer, "pooled", "10", Guid.NewGuid(), 0, string.Empty, []);
        server.Network.AddPlayer(player);

        int receivedValue = 0;
        server.Network.Events.Subscribe(new PacketEvent<CountingPacket>(), (_, _, packet) => receivedValue = packet.Value);

        byte[] raw = [unchecked((byte)PacketCompressionAlgorithm.None), 3, 0xCA, 0x01, 0x2A];
        byte[] rented = System.Buffers.ArrayPool<byte>.Shared.Rent(raw.Length);
        raw.CopyTo(rented, 0);
        NetworkEvent networkEvent = new(NetworkEventType.Payload, peer, DeliveryMode.Reliable, rented.AsMemory(0, raw.Length)) {
            PooledBuffer = rented
        };

        Assert.True(world.Enqueue(networkEvent, takePooledOwnership: true));
        world.Tick();
        Assert.Equal(42, receivedValue);
    }

    [Fact]
    public void EventEmitterDispatchesFastTableAndOverflowPacketIds() {
        EventEmitter emitter = new();
        int fastValue = 0;
        int overflowValue = 0;
        emitter.Subscribe(new PacketEvent<CountingPacket>(), (_, _, packet) => fastValue = packet.Value);
        emitter.Subscribe(new PacketEvent<OverflowPacket>(), (_, _, packet) => overflowValue = packet.Value);

        Assert.Equal(nameof(CountingPacket), emitter.PacketName(202));
        Assert.Equal(nameof(OverflowPacket), emitter.PacketName(1500));

        byte[] payload = [0x2A];
        Assert.True(emitter.Emit(202, new NetworkPeer(1), null, payload));
        Assert.True(emitter.Emit(1500, new NetworkPeer(1), null, payload));
        Assert.False(emitter.Emit(999, new NetworkPeer(1), null, payload));
        Assert.False(emitter.Emit(2048, new NetworkPeer(1), null, payload));
        Assert.Equal(42, fastValue);
        Assert.Equal(42, overflowValue);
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

    [PacketId(202)]
    private sealed class CountingPacket : DataPacket {
        public int Value;
        public int SerializeCalls;

        public override void Serialize(ref BinaryWriter writer) {
            SerializeCalls++;
            writer.WriteVarUInt((uint)Value);
        }

        public override void Deserialize(ref BinaryReader reader) => Value = (int)reader.ReadVarUInt();
    }

    [PacketId(1500)]
    private sealed class OverflowPacket : DataPacket {
        public int Value;

        public override void Serialize(ref BinaryWriter writer) => writer.WriteVarUInt((uint)Value);

        public override void Deserialize(ref BinaryReader reader) => Value = (int)reader.ReadVarUInt();
    }
}
