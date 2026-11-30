using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Reflection;
using System.Text.Json;
using Basalt.Binary;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Worlds;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Basalt.Events.Players;
using BasaltBE.Basalt.Network.Events;
using BasaltBE.Basalt.Network.Handlers;
using BasaltBE.Basalt.Network.ResourcePacks;
using BasaltBE.Basalt.Network.Types;
using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Warmup;
using BasaltBE.Logging;
using BasaltBE.Network;
using BasaltBE.Network.Enums;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Basalt.Network;

[Warmup]
public sealed class NetworkManager : IDisposable {
    private const int MaximumBatchLength = 4 * 1024 * 1024;
    private const int MovementPacketCapacity = 64;
    private const int LowPressureBatchTargetBytes = 1400;
    private const int QueuePressureThresholdBytes = 16 * 1024;
    private const int OutgoingBatchTargetBytes = 8 * 1024;
    internal const ushort CompressionThreshold = 512;

    private static readonly ScopedLogger Log = Logger.Scoped("DedicatedServer");
    private static readonly ConcurrentDictionary<Type, uint> packetIds = [];
    private readonly BasaltBE.Network.NetworkServer transport;
    internal readonly LoginHandler Login;
    private byte[]? networkSettingsReply;
    internal readonly Server Server;
    internal readonly ResourcePackManager ResourcePacks;
    internal readonly ServerAdvertisement Advertisement;
    public readonly SerializedPacketPalette SerializedPackets;
    // For now players live here, they will be moved to per world
    private readonly ConcurrentDictionary<NetworkPeer, Player> players = [];
    private readonly ConcurrentQueue<Player> removedPlayers = new();
    private readonly Lock rosterSync = new();
    private readonly ConcurrentDictionary<NetworkPeer, byte> compressionPeers = [];
    private readonly ConcurrentDictionary<NetworkPeer, OutgoingPacketQueue> outgoingPackets = [];
    private int disposed;
    [ThreadStatic] private static PooledBufferStream? compressionBuffer;
    [ThreadStatic] private static BinaryStream? packetBuffer;

    private readonly ConcurrentDictionary<NetworkPeer, InboundConnection> inbound = [];

    private sealed class InboundConnection {
        internal int Messages;
        internal long Bytes;
        internal int Closed;
    }

    private sealed class OutgoingPacketQueue : IDisposable {
        internal readonly PooledBufferStream Reliable = new(OutgoingBatchTargetBytes + MovementPacketCapacity, reserveMarker: true);
        internal readonly PooledBufferStream Unreliable = new(OutgoingBatchTargetBytes + MovementPacketCapacity, reserveMarker: true);

        public void Dispose() {
            Reliable.Dispose();
            Unreliable.Dispose();
        }
    }

    public readonly EventEmitter Events = new();

    internal NetworkManager(
        Server server,
        NetworkServerOptions options,
        IServerIdentity? identity,
        ResourcePackManager resourcePacks
    ) {
        Server = server;
        transport = new BasaltBE.Network.NetworkServer(options, identity);
        Advertisement = options.Advertisement;
        ResourcePacks = resourcePacks;
        SerializedPackets = new SerializedPacketPalette(this);
        Login = new LoginHandler(this);
        Events.Subscribe(PacketEvents.RequestNetworkSettings, new RequestNetworkSettingsHandler(this).Handle);
        Events.Subscribe(PacketEvents.Login, Login.Handle);
        Events.Subscribe(PacketEvents.ClientCacheStatus, new ClientCacheStatusHandler(this).Handle);
        Events.Subscribe(PacketEvents.ContainerClose, new ContainerCloseHandler().Handle);
        Events.Subscribe(PacketEvents.Interact, new InteractHandler().Handle);
        Events.Subscribe(PacketEvents.BlockPickRequest, new BlockPickRequestHandler().Handle);
        Events.Subscribe(PacketEvents.InventoryTransaction, new InventoryTransactionHandler().Handle);
        Events.Subscribe(PacketEvents.MobEquipment, new MobEquipmentHandler().Handle);
        Events.Subscribe(PacketEvents.Animate, new AnimateHandler().Handle);
        Events.Subscribe(PacketEvents.Text, new TextHandler().Handle);
        Events.Subscribe(PacketEvents.ModalFormResponse, new ModalFormResponseHandler().Handle);
        Events.Subscribe(PacketEvents.ServerboundDataStore, new ServerboundDataStoreHandler().Handle);
        Events.Subscribe(PacketEvents.CommandRequest, new CommandRequestHandler().Handle);
        Events.Subscribe(PacketEvents.ItemStackRequest, new ItemStackRequestHandler().Handle);
        Events.Subscribe(PacketEvents.PlayerAuthInput, new PlayerAuthInputHandler().Handle);
        Events.Subscribe(PacketEvents.Respawn, new RespawnHandler().Handle);
        Events.Subscribe(PacketEvents.PacketViolationWarning, new PacketViolationWarningHandler().Handle);
        Events.Subscribe(PacketEvents.RequestChunkRadius, new RequestChunkRadiusHandler(this).Handle);
        Events.Subscribe(PacketEvents.SetLocalPlayerAsInitialized, new SetLocalPlayerAsInitializedHandler().Handle);
        ResourcePackClientResponseHandler resourcePackResponse = new(this);
        Events.Subscribe(PacketEvents.ResourcePackClientResponse, resourcePackResponse.Handle);
        Events.Subscribe(PacketEvents.ResourcePackChunkRequest, new ResourcePackChunkRequestHandler(this).Handle);
    }

    public void Start() {
        using ProfilerZone zone = Profiler.Zone("Network.Start");
        Login.Start();
        networkSettingsReply = PreparePacket(RequestNetworkSettingsHandler.Settings, compressionNegotiated: false);

        transport.Start(OnMessage);
    }

    internal void SendPacket(Player player, DataPacket packet, bool reliable = true, bool immediate = false) {
        ArgumentNullException.ThrowIfNull(player);
        if (!players.TryGetValue(player.Peer, out Player? current) || !ReferenceEquals(current, player))
            throw new PeerDisconnectedException(player.Peer);
        SendPacket(player.Peer, player, packet, true, PacketCompressionAlgorithm.ZLib,
            reliability: reliable ? DeliveryMode.Reliable : DeliveryMode.Unreliable,
            immediate: immediate);
    }

    internal void SendPacket(Player player, ReadOnlySpan<DataPacket> packets, bool reliable = true, bool immediate = false) {
        if (packets.IsEmpty) throw new ArgumentException("At least one packet is required.", nameof(packets));
        ArgumentNullException.ThrowIfNull(player);
        if (!players.TryGetValue(player.Peer, out Player? current) || !ReferenceEquals(current, player))
            throw new PeerDisconnectedException(player.Peer);
        SendPacket(player.Peer, player, null, true, PacketCompressionAlgorithm.ZLib,
            reliability: reliable ? DeliveryMode.Reliable : DeliveryMode.Unreliable,
            immediate: immediate, packets: packets);
    }

    internal void SendPacket(Player player, DataPacket packet, bool compress, PacketCompressionAlgorithm method) {
        ArgumentNullException.ThrowIfNull(player);
        if (!players.TryGetValue(player.Peer, out Player? current) || !ReferenceEquals(current, player))
            throw new PeerDisconnectedException(player.Peer);
        SendPacket(player.Peer, player, packet, compress, method, immediate: true);
    }

    internal bool CompressionNegotiated(NetworkPeer peer) => compressionPeers.ContainsKey(peer);

    internal void SetCompression(NetworkPeer peer) => compressionPeers.TryAdd(peer, 0);

    internal void SendNetworkSettings(NetworkPeer peer) {
        if (networkSettingsReply is { } reply) transport.Send(peer, reply, DeliveryMode.Reliable);
        else SendPacket(peer, RequestNetworkSettingsHandler.Settings, compress: false);
    }

    internal byte[] PreparePacket(DataPacket packet, bool compressionNegotiated = true) {
        using BinaryStream body = BinaryStream.Rent(MaximumBatchLength);
        BinaryWriter writer = body.GetWriter();
        writer.WriteVarUInt(GetPacketId(packet));
        packet.Serialize(ref writer);
        return PrepareBatch(body.Buffer[..body.Offset], compressionNegotiated);
    }

    internal byte[] PreparePackets(ReadOnlySpan<DataPacket> packets, bool compressionNegotiated = true) {
        if (packets.IsEmpty) throw new ArgumentException("At least one packet is required.", nameof(packets));
        using BinaryStream batch = BinaryStream.Rent(MaximumBatchLength);
        int batchLength = 0;
        for (int index = 0; index < packets.Length; index++) {
            DataPacket packet = packets[index];
            if (batchLength > MaximumBatchLength - 5)
                throw new InvalidDataException("Bedrock packet batch exceeds the configured limit.");
            int bodyOffset = batchLength + 5;
            batch.Offset = bodyOffset;

            BinaryWriter writer = batch.GetWriter();
            writer.WriteVarUInt(GetPacketId(packet));
            packet.Serialize(ref writer);

            int packetLength = batch.Offset - bodyOffset;
            if (packetLength > MaximumBatchLength - batchLength - 5)
                throw new InvalidDataException("Bedrock packet batch exceeds the configured limit.");

            int prefixOffset = batchLength;
            BinaryWriter prefixWriter = new(batch.Buffer.Span, ref prefixOffset);

            prefixWriter.WriteVarUInt((uint)packetLength);
            batch.Buffer.Span.Slice(bodyOffset, packetLength).CopyTo(batch.Buffer.Span[prefixOffset..]);
            batchLength = prefixOffset + packetLength;
        }
        return CompressPreparedBatch(batch.Buffer[..batchLength], compressionNegotiated);
    }

    private static byte[] PrepareBatch(ReadOnlyMemory<byte> packet, bool compressionNegotiated) {
        if (packet.Length > MaximumBatchLength - 5)
            throw new InvalidDataException("Bedrock packet batch exceeds the configured limit.");

        using BinaryStream framed = BinaryStream.Rent(packet.Length + 5);
        int batchOffset = 0;
        BinaryWriter batchWriter = new(framed.Buffer.Span, ref batchOffset);
        batchWriter.WriteVarUInt((uint)packet.Length);
        packet.Span.CopyTo(framed.Buffer.Span[batchOffset..]);
        int batchLength = batchOffset + packet.Length;
        return CompressPreparedBatch(framed.Buffer[..batchLength], compressionNegotiated);
    }

    private static byte[] CompressPreparedBatch(ReadOnlyMemory<byte> payload, bool compressionNegotiated) {
        if (!compressionNegotiated) return payload.ToArray();
        if (payload.Length >= CompressionThreshold) {
            using PooledBufferStream compressedBatch = new(payload.Length + 1);
            compressedBatch.WriteByte((byte)PacketCompressionAlgorithm.ZLib);
            using (DeflateStream deflater = new(compressedBatch, CompressionLevel.Fastest, true))
                deflater.Write(payload.Span);
            if (compressedBatch.Length - 1 < payload.Length) return compressedBatch.WrittenMemory.ToArray();
        }

        byte[] markedBatch = new byte[payload.Length + 1];
        markedBatch[0] = unchecked((byte)PacketCompressionAlgorithm.None);
        payload.Span.CopyTo(markedBatch.AsSpan(1));
        return markedBatch;
    }

    internal void SendPreparedPacket(Player player, ReadOnlyMemory<byte> payload) {
        ArgumentNullException.ThrowIfNull(player);
        SendPreparedPackets(player, MemoryMarshal.CreateReadOnlySpan(ref payload, 1));
    }

    internal void SendPreparedPackets(Player player, ReadOnlySpan<ReadOnlyMemory<byte>> payloads) {
        if (!players.TryGetValue(player.Peer, out Player? current) || !ReferenceEquals(current, player))
            throw new PeerDisconnectedException(player.Peer);

        using Lock.Scope sync = player.Sync.EnterScope();
        if (player.Disposed) throw new ObjectDisposedException(nameof(Player));
        if (outgoingPackets.TryGetValue(player.Peer, out OutgoingPacketQueue? queue)) FlushPackets(player, queue);
        foreach (ReadOnlyMemory<byte> payload in payloads)
            transport.Send(player.Peer, payload, DeliveryMode.Reliable);
    }

    internal void FlushPackets(Player player) {
        using ProfilerZone profile = Profiler.Zone("Network.FlushPackets");
        ArgumentNullException.ThrowIfNull(player);
        using Lock.Scope sync = player.Sync.EnterScope();
        if (player.Disposed || !outgoingPackets.TryGetValue(player.Peer, out OutgoingPacketQueue? queue)) return;

        FlushPackets(player, queue);
    }

    private void FlushPackets(Player player, OutgoingPacketQueue queue) {
        using ProfilerZone profile = Profiler.Zone("Network.FlushPackets");
        if (queue.Reliable.Length > 0) {
            SendBatch(player.Peer, queue.Reliable.WrittenMemory, true, true,
                PacketCompressionAlgorithm.ZLib, null, DeliveryMode.Reliable, queue.Reliable.MarkerFrame);
            queue.Reliable.Clear();
        }
        if (queue.Unreliable.Length > 0) {
            SendBatch(player.Peer, queue.Unreliable.WrittenMemory, true, true,
                PacketCompressionAlgorithm.ZLib, null, DeliveryMode.Unreliable, queue.Unreliable.MarkerFrame);
            queue.Unreliable.Clear();
        }
    }

    private void QueuePackets(Player player, ReadOnlyMemory<byte> packets, DeliveryMode reliability) {
        OutgoingPacketQueue queue = outgoingPackets.GetOrAdd(player.Peer, static _ => new OutgoingPacketQueue());
        PooledBufferStream pending = reliability == DeliveryMode.Unreliable ? queue.Unreliable : queue.Reliable;
        if (pending.Length + packets.Length < LowPressureBatchTargetBytes) {
            pending.Write(packets.Span);
            return;
        }

        int batchTargetBytes = OutgoingBatchTargetBytes;
        if (packets.Length < OutgoingBatchTargetBytes &&
            transport.GetQueuedSendBytes(player.Peer) < QueuePressureThresholdBytes)
            batchTargetBytes = LowPressureBatchTargetBytes;
        if (pending.Length + packets.Length > batchTargetBytes) {
            if (pending.Length > 0) {
                SendBatch(player.Peer, pending.WrittenMemory, true, true,
                    PacketCompressionAlgorithm.ZLib, null, reliability, pending.MarkerFrame);
                pending.Clear();
            }

            if (packets.Length > batchTargetBytes) {
                SendBatch(player.Peer, packets, true, true,
                    PacketCompressionAlgorithm.ZLib, null, reliability);
                return;
            }
        }

        pending.Write(packets.Span);
        if (pending.Length >= batchTargetBytes) {
            SendBatch(player.Peer, pending.WrittenMemory, true, true,
                PacketCompressionAlgorithm.ZLib, null, reliability, pending.MarkerFrame);
            pending.Clear();
        }
    }

    internal bool PeerConnected(NetworkPeer peer) =>
        inbound.TryGetValue(peer, out InboundConnection? connection) && Volatile.Read(ref connection.Closed) == 0;

    internal ulong GetQueuedSendBytes(Player player) => transport.GetQueuedSendBytes(player.Peer);

    internal void Disconnect(NetworkPeer peer) => transport.Disconnect(peer);

    internal void SendPacket(
        NetworkPeer peer,
        DataPacket packet,
        bool compress = true,
        PacketCompressionAlgorithm method = PacketCompressionAlgorithm.ZLib
    ) => SendPacket(peer, null, packet, compress, method);

    internal void AddPlayer(Player player) {
        using ProfilerZone zone = Profiler.Zone("Network.AddPlayer");
        long rosterLength = player.RosterEntrySize;
        foreach (Player existing in players.Values) rosterLength += existing.RosterEntrySize;
        if (players.Count >= 1000 || rosterLength > MaximumBatchLength - 16)
            throw new InvalidDataException("The player list exceeds the supported network payload size.");
        if (!players.TryAdd(player.Peer, player)) throw new InvalidDataException("Peer already has a Bedrock player.");

        try {
            player.World.AddPlayer(player);
        } catch {
            players.TryRemove(player.Peer, out _);
            throw;
        }
    }

    internal void RemovePlayer(NetworkPeer peer) {
        long started = Stopwatch.GetTimestamp();
        using ProfilerZone zone = Profiler.Zone("Network.RemovePlayer");
        if (!players.TryGetValue(peer, out Player? player)) return;

        using Lock.Scope tickSync = player.TickSync.EnterScope();
        if (!players.TryRemove(peer, out Player? removed) || !ReferenceEquals(player, removed)) return;

        if (outgoingPackets.TryRemove(peer, out OutgoingPacketQueue? queue)) queue.Dispose();
        long beforeSave = Stopwatch.GetTimestamp();
        Server.PlayerData.Save(player);
        long afterSave = Stopwatch.GetTimestamp();
        player.OnDespawn();
        player.World.RemovePlayer(player);
        lock (rosterSync) {
            if (player.Listed) {
                player.Listed = false;
                if (!Server.Started) removedPlayers.Enqueue(player);
                else {
                    foreach (var world in Server.Worlds) {
                        foreach (Dimension dimension in world.Dimensions.Values) dimension.RemovedPlayers.Enqueue(player);
                    }
                }
            }
        }
        player.Dispose();
        PlayerDisconnectEvent disconnected = new(player);
        long beforeEvent = Stopwatch.GetTimestamp();
        Server.Events.Emit(disconnected);
        long finished = Stopwatch.GetTimestamp();
        if (Stopwatch.GetElapsedTime(started, finished).TotalMilliseconds >= 20) {
            double removal = Stopwatch.GetElapsedTime(started, beforeSave).TotalMilliseconds;
            double save = Stopwatch.GetElapsedTime(beforeSave, afterSave).TotalMilliseconds;
            double cleanup = Stopwatch.GetElapsedTime(afterSave, beforeEvent).TotalMilliseconds;
            double listeners = Stopwatch.GetElapsedTime(beforeEvent, finished).TotalMilliseconds;
            Logger.Scoped("Network").Warn(FormattableString.Invariant(
                $"Slow disconnect (connection removal: {removal:F3} ms, player save: {save:F3} ms, cleanup: {cleanup:F3} ms, listeners: {listeners:F3} ms)."
            ));
        }
    }

    internal void Tick(Dimension? dimension = null) {
        ReadOnlySpan<Player> currentPlayers = dimension is null ? players.Values.ToArray() : dimension.GetPlayers();
        ConcurrentQueue<Player> removals = dimension?.RemovedPlayers ?? removedPlayers;
        if (currentPlayers.IsEmpty && removals.IsEmpty) return;

        using ProfilerZone profile = Profiler.Zone("Network.Tick");
        while (removals.TryDequeue(out Player? removed)) {
            if (currentPlayers.IsEmpty) continue;

            PlayerListPacket removal = new() {
                Entries = [new PlayerListEntry {
                    Action = PlayerListAction.Remove,
                    RemoveEntry = new PlayerListRemoveEntry { Uuid = removed.ListEntry.AddEntry!.Uuid }
                }]
            };
            foreach (Player recipient in currentPlayers) {
                using Lock.Scope tickSync = recipient.TickSync.EnterScope();
                if (!recipient.Listed || recipient.Disposed) continue;
                try {
                    recipient.GetTrait<Entities.Traits.PlayerChunkRenderingTrait>()?.RemoveEntity(removed);
                    recipient.SendPacket(removal);
                } catch (Exception error) when (error is PeerDisconnectedException or ObjectDisposedException) {
                    // Remaining ppl still need the removal.
                }
            }
        }
        foreach (Player player in currentPlayers) {
            using Lock.Scope tickSync = player.TickSync.EnterScope();
            if (player.Spawned && !player.Disposed && !player.Listed) {
                try {
                    UpdatePlayerList(player);
                } catch (Exception error) when (error is PeerDisconnectedException or ObjectDisposedException) {
                    RemovePlayer(player.Peer);
                }
            }
        }
    }

    internal void UpdatePlayerList(Player player) {
        using Lock.Scope rosterLock = rosterSync.EnterScope();
        if (player.Listed || player.Disposed || !player.Spawned) return;
        Player[] existing = players.Values.Where(other => other.Listed && !other.Disposed &&
            !ReferenceEquals(other, player)).ToArray();
        PlayerListPacket roster = new() { Entries = new PlayerListEntry[existing.Length] };

        for (int index = 0; index < existing.Length; index++)
            roster.Entries[index] = existing[index].ListEntry;

        player.SendPacket(roster);
        player.Listed = true;
        if (existing.Length == 0) return;

        PlayerListPacket addition = new() { Entries = [player.ListEntry] };
        using BinaryStream stream = BinaryStream.Rent(checked((int)player.RosterEntrySize));
        BinaryWriter writer = stream.GetWriter();
        addition.Serialize(ref writer);

        SendPacket(existing[0].Peer, existing[0], addition, true, PacketCompressionAlgorithm.ZLib,
            stream.Buffer[..stream.Offset], existing);
    }

    public void Dispose() {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;

        using ProfilerZone zone = Profiler.Zone("Network.Dispose");
        transport.Dispose();
        Login.Dispose();
        foreach (NetworkPeer peer in players.Keys) RemovePlayer(peer);
        foreach (OutgoingPacketQueue queue in outgoingPackets.Values) queue.Dispose();
        outgoingPackets.Clear();
        removedPlayers.Clear();
        compressionPeers.Clear();
        inbound.Clear();
    }

    internal void OnMessage(NetworkEvent message) {
        if (message.Type == NetworkEventType.Connected) {
            if (inbound.Count >= 4096) transport.Disconnect(message.Peer);
            else inbound.TryAdd(message.Peer, new InboundConnection());
            return;
        }
        if (!Server.Started) {
            ProcessMessage(message);
            return;
        }
        if (!inbound.TryGetValue(message.Peer, out InboundConnection? connection) ||
            Volatile.Read(ref connection.Closed) != 0)
            return;
        var world = players.TryGetValue(message.Peer, out Player? player) ? player.World : Server.GetWorld();
        if (message.Type == NetworkEventType.Disconnected) {
            Interlocked.Exchange(ref connection.Closed, 1);
            world.Enqueue(message);
            return;
        }
        int length = message.Payload.Length;
        int messages = Interlocked.Increment(ref connection.Messages);
        long bytes = Interlocked.Add(ref connection.Bytes, length);
        if (messages <= 256 && bytes <= MaximumBatchLength * 2L && world.Enqueue(message)) return;
        Interlocked.Decrement(ref connection.Messages);
        Interlocked.Add(ref connection.Bytes, -length);
        if (Interlocked.Exchange(ref connection.Closed, 1) == 0) {
            Logger.Scoped("Network").Warn("Disconnecting peer: inbound queue limit reached.");
            world.Enqueue(new NetworkEvent(NetworkEventType.Disconnected, message.Peer, message.Delivery, default));
            transport.Disconnect(message.Peer);
        }
    }

    internal void ReleaseInbound(NetworkEvent message) {
        if (message.Type != NetworkEventType.Payload) return;
        if (inbound.TryGetValue(message.Peer, out InboundConnection? connection)) {
            Interlocked.Decrement(ref connection.Messages);
            Interlocked.Add(ref connection.Bytes, -message.Payload.Length);
        }
    }

    internal void ProcessMessage(NetworkEvent message, World? owner = null) {
        using ProfilerZone messageZone = Profiler.Zone("Network.OnMessage");
        if (message.Type == NetworkEventType.Connected) return;

        if (owner is not null && players.TryGetValue(message.Peer, out Player? currentPlayer) &&
            !ReferenceEquals(currentPlayer.World, owner)) {
            if (message.Type == NetworkEventType.Disconnected) currentPlayer.World.Enqueue(message);
            else OnMessage(message);
            return;
        }

        if (message.Type == NetworkEventType.Disconnected) {
            Login.Disconnected(message.Peer);
            if (players.TryGetValue(message.Peer, out Player? disconnectedPlayer))
                Logger.Scoped("Network").Info($"Player {disconnectedPlayer.Username} Disconnected.");
            RemovePlayer(message.Peer);
            compressionPeers.TryRemove(message.Peer, out _);
            inbound.TryRemove(message.Peer, out _);
            return;
        }

        Player? player = players.GetValueOrDefault(message.Peer);
        byte[]? decompressed = null;
        uint? currentPacketId = null;
        ReadOnlyMemory<byte> currentPacketPayload = default;
        bool compressionNegotiated = player is not null || CompressionNegotiated(message.Peer);
        try {
            ReadOnlyMemory<byte> payload = message.Payload;
            ReadOnlyMemory<byte> batch = payload;
            if (compressionNegotiated) {
                if (payload.IsEmpty) throw new InvalidDataException("Bedrock packet batch is empty.");
                byte marker = payload.Span[0];
                if (marker == unchecked((byte)PacketCompressionAlgorithm.None)) batch = payload[1..];
                else if (marker == (byte)PacketCompressionAlgorithm.Snappy)
                    throw new NotSupportedException("Bedrock Snappy compression is not supported.");
                else if (marker == (byte)PacketCompressionAlgorithm.ZLib) {
                    using ProfilerZone decompressZone = Profiler.Zone("Network.Decompress");
                    long started = owner is null ? 0 : Stopwatch.GetTimestamp();
                    try {
                        batch = Decompress(payload[1..], ref decompressed);
                    } finally {
                        if (owner is not null) owner.InboundDecompression += Stopwatch.GetTimestamp() - started;
                    }
                } else {
                    throw new InvalidDataException($"Unsupported Bedrock compression marker 0x{marker:X2}.");
                }
            }

            if (batch.IsEmpty || batch.Length > MaximumBatchLength)
                throw new InvalidDataException("Bedrock packet batch length is invalid.");

            int offset = 0;
            while (offset < batch.Length) {
                using ProfilerZone packetZone = Profiler.Zone("Network.ReadPacket");
                BinaryReader reader = new(batch.Span, ref offset);
                uint packetLength = reader.ReadVarUInt();
                if (packetLength == 0 || packetLength > reader.Remaining)
                    throw new InvalidDataException("Bedrock packet length is invalid.");
                int packetEnd = checked(offset + (int)packetLength);
                BinaryReader packetReader = new(batch.Span[..packetEnd], ref offset);
                uint packetId = packetReader.ReadVarUInt();
                currentPacketId = packetId;
                ReadOnlyMemory<byte> packetPayload = batch.Slice(offset, packetEnd - offset);
                currentPacketPayload = packetPayload;
                offset = packetEnd;
                Logger.Scoped("Network").Debug(
                    $"Received Bedrock packet 0x{packetId:X} ({packetLength} bytes)."
                );
                if (player is null && packetId != PacketEvents.Login.PacketId && packetId != PacketEvents.RequestNetworkSettings.PacketId)
                    throw new InvalidDataException("Bedrock packet arrived before Login.");
                bool handled;
                long dispatchStarted = owner is null ? 0 : Stopwatch.GetTimestamp();
                try {
                    using (Profiler.Zone("Network.DispatchPacket"))
                        handled = Events.Emit(packetId, message.Peer, player, packetPayload);
                } finally {
                    owner?.RecordInboundPacket(packetId, Stopwatch.GetTimestamp() - dispatchStarted);
                }
                if (!handled) {
                    Logger.Scoped("Network").Debug($"Ignoring unhandled Bedrock packet 0x{packetId:X} ({packetLength} bytes).");
                    continue;
                }

                player = players.GetValueOrDefault(message.Peer);
            }
        } catch (PeerDisconnectedException) {
        } catch (Exception error) when (
            error is InvalidDataException
                or EndOfStreamException
                or NotSupportedException
                or CryptographicException
                or JsonException
                or InvalidOperationException
                or ArgumentException
                or IOException
                or HttpRequestException
                or TaskCanceledException
        ) {
            ReadOnlySpan<byte> packetPrefix = currentPacketPayload.Span[..Math.Min(24, currentPacketPayload.Length)];
            ReadOnlySpan<byte> payloadPrefix = message.Payload.Span[..Math.Min(8, message.Payload.Length)];
            string packetData = $"packet prefix: {Convert.ToHexString(packetPrefix)}" +
                (currentPacketPayload.Length > packetPrefix.Length ? " (truncated)" : string.Empty);
            Logger.Scoped("Network").Error(
                $"Bedrock packet processing failed at packet 0x{currentPacketId:X}: {error.Message} " +
                $"(compression: {(compressionNegotiated ? PacketCompressionAlgorithm.ZLib.ToString() : "not negotiated")}, " +
                $"{packetData}, payload prefix: {Convert.ToHexString(payloadPrefix)})."
            );
        } finally {
            if (decompressed is not null) {
                CryptographicOperations.ZeroMemory(decompressed);
                ArrayPool<byte>.Shared.Return(decompressed);
            }
        }
    }

    private void SendPacket(
        NetworkPeer peer,
        Player? player,
        DataPacket? packet,
        bool compress,
        PacketCompressionAlgorithm method,
        ReadOnlyMemory<byte>? serializedPayload = null,
        Player[]? recipients = null,
        DeliveryMode reliability = DeliveryMode.Reliable,
        int packetBufferCapacity = MaximumBatchLength,
        bool immediate = false,
        ReadOnlySpan<DataPacket> packets = default
    ) {
        using ProfilerZone sendZone = Profiler.Zone("Network.SendPacket");
        if (packet is null && packets.IsEmpty) throw new ArgumentException("At least one packet is required.", nameof(packet));
        if (packet is not null && !packets.IsEmpty)
            throw new ArgumentException("Send either one packet or a packet span.", nameof(packets));
        if (serializedPayload is not null && packet is null)
            throw new ArgumentException("Serialized payloads require a packet.", nameof(serializedPayload));

        using Lock.Scope sync = player is null || recipients is not null ? default : player.Sync.EnterScope();
        if (recipients is null && player?.Disposed == true) throw new ObjectDisposedException(nameof(Player));
        BinaryStream? packetStream = packetBuffer;
        packetBuffer = null;
        if (packetStream is not null && packetStream.Buffer.Length < packetBufferCapacity) {
            ((IDisposable)packetStream).Dispose();
            packetStream = null;
        }
        packetStream ??= BinaryStream.Rent(packetBufferCapacity);
        packetStream.Offset = 0;
        int writtenLength = 0;
        try {
            int batchStart = 0;
            int batchLength = 0;
            int packetCount = packet is null ? packets.Length : 1;
            bool queueForPlayer = player is not null && compress &&
                method == PacketCompressionAlgorithm.ZLib && !immediate;
            Span<int> frameEnds = queueForPlayer && recipients is null && packetCount is > 1 and <= 64
                ? stackalloc int[packetCount]
                : [];
            for (int index = 0; index < packetCount; index++) {
                DataPacket currentPacket = packet ?? packets[index];
                if (batchLength > MaximumBatchLength - 5)
                    throw new InvalidDataException("Bedrock packet batch exceeds the configured limit.");
                int bodyOffset = batchLength + 5;
                packetStream.Offset = bodyOffset;
                using (Profiler.Zone("Network.SerializePacket")) {
                    BinaryWriter packetWriter = packetStream.GetWriter();
                    packetWriter.WriteVarUInt(GetPacketId(currentPacket));
                    if (serializedPayload is ReadOnlyMemory<byte> cachedPayload) packetWriter.WriteBytes(cachedPayload.Span);
                    else currentPacket.Serialize(ref packetWriter);
                }
                int packetLength = packetStream.Offset - bodyOffset;
                writtenLength = Math.Max(writtenLength, packetStream.Offset);
                if (packetLength > MaximumBatchLength - batchLength - 5)
                    throw new InvalidDataException("Bedrock packet batch exceeds the configured limit.");
                Logger.Scoped("Network").Debug(
                    $"Sending Bedrock packet ({currentPacket.GetType().Name}, {packetLength} bytes)."
                );

                if (packetCount == 1) {
                    int prefixLength = (System.Numerics.BitOperations.Log2((uint)packetLength) / 7) + 1;
                    batchStart = bodyOffset - prefixLength;
                    int prefixOffset = batchStart;
                    BinaryWriter batchWriter = new(packetStream.Buffer.Span, ref prefixOffset);
                    batchWriter.WriteVarUInt((uint)packetLength);
                    batchLength = packetStream.Offset;
                } else {
                    int prefixOffset = batchLength;
                    BinaryWriter batchWriter = new(packetStream.Buffer.Span, ref prefixOffset);
                    batchWriter.WriteVarUInt((uint)packetLength);
                    packetStream.Buffer.Span.Slice(bodyOffset, packetLength).CopyTo(packetStream.Buffer.Span[prefixOffset..]);
                    batchLength = prefixOffset + packetLength;
                    packetStream.Offset = batchLength;
                    if (!frameEnds.IsEmpty) frameEnds[index] = batchLength;
                }
            }
            ReadOnlyMemory<byte> payload = packetStream.Buffer[batchStart..batchLength];
            if (player is not null && queueForPlayer) {
                if (!frameEnds.IsEmpty) {
                    int frameStart = 0;
                    foreach (int frameEnd in frameEnds) {
                        QueuePackets(player, payload[frameStart..frameEnd], reliability);
                        frameStart = frameEnd;
                    }
                } else if (recipients is null && packetCount > 1) {
                    int offset = 0;
                    BinaryReader reader = new(payload.Span, ref offset);
                    while (reader.Remaining > 0) {
                        int frameOffset = offset;
                        uint packetLength = reader.ReadVarUInt();
                        if (packetLength == 0 || packetLength > reader.Remaining)
                            throw new InvalidDataException("The serialized packet batch is invalid.");
                        offset += checked((int)packetLength);
                        QueuePackets(player, payload.Slice(frameOffset, offset - frameOffset), reliability);
                    }
                } else if (recipients is null)
                    QueuePackets(player, payload, reliability);
                else {
                    foreach (Player recipient in recipients) {
                        using Lock.Scope recipientSync = recipient.Sync.EnterScope();
                        if (recipient.Disposed || !players.TryGetValue(recipient.Peer, out Player? current) ||
                            !ReferenceEquals(current, recipient))
                            continue;
                        QueuePackets(recipient, payload, reliability);
                    }
                }
            } else {
                if (player is not null && outgoingPackets.TryGetValue(peer, out OutgoingPacketQueue? queue))
                    FlushPackets(player, queue);
                Memory<byte> markerFrame = batchStart > 0 ? packetStream.Buffer[(batchStart - 1)..batchLength] : default;
                SendBatch(peer, payload, player is not null || CompressionNegotiated(peer), compress, method, recipients,
                    reliability, markerFrame);
            }
        } finally {
            CryptographicOperations.ZeroMemory(packetStream.Buffer.Span[..Math.Max(packetStream.Offset, writtenLength)]);
            packetStream.Offset = 0;
            if (packetBuffer is null && packetStream.Buffer.Length <= MaximumBatchLength) packetBuffer = packetStream;
            else ((IDisposable)packetStream).Dispose();
        }
    }

    private void SendBatch(
        NetworkPeer peer,
        ReadOnlyMemory<byte> payload,
        bool compressionNegotiated,
        bool compress,
        PacketCompressionAlgorithm method,
        Player[]? recipients,
        DeliveryMode reliability,
        Memory<byte> markerFrame = default
    ) {
        byte[]? markedBatch = null;
        PooledBufferStream? compressedBatch = null;
        int markedBatchLength = 0;
        bool compressed = false;
        try {
            if (compressionNegotiated && compress) {
                using ProfilerZone compressionZone = Profiler.Zone("Network.CompressPacket");
                if (method == PacketCompressionAlgorithm.Snappy)
                    throw new NotSupportedException("Bedrock Snappy compression is not supported.");
                if (method == PacketCompressionAlgorithm.ZLib && payload.Length >= CompressionThreshold) {
                    compressedBatch = compressionBuffer ?? new PooledBufferStream(Math.Min(payload.Length + 1, OutgoingBatchTargetBytes));
                    compressionBuffer = null;
                    compressedBatch.WriteByte((byte)method);
                    using (DeflateStream deflater = new(compressedBatch, CompressionLevel.Fastest, true))
                        deflater.Write(payload.Span);
                    if (compressedBatch.Length - 1 < payload.Length) {
                        payload = compressedBatch.WrittenMemory;
                        compressed = true;
                    }
                }

                if (!compressed) {
                    if (markerFrame.IsEmpty) {
                        markedBatchLength = payload.Length + 1;
                        markedBatch = ArrayPool<byte>.Shared.Rent(markedBatchLength);
                        markerFrame = markedBatch.AsMemory(0, markedBatchLength);
                        payload.Span.CopyTo(markerFrame.Span[1..]);
                    }
                    markerFrame.Span[0] = unchecked((byte)PacketCompressionAlgorithm.None);
                    payload = markerFrame;
                }
            }

            using ProfilerZone transportZone = Profiler.Zone("Network.TransportSend");
            if (recipients is null) {
                transport.Send(peer, payload, reliability);
            } else {
                foreach (Player recipient in recipients) {
                    using Lock.Scope recipientSync = recipient.Sync.EnterScope();
                    if (recipient.Disposed || !players.TryGetValue(recipient.Peer, out Player? current) ||
                        !ReferenceEquals(current, recipient))
                        continue;
                    try {
                        transport.Send(recipient.Peer, payload, reliability);
                    } catch (PeerDisconnectedException) {
                    }
                }
            }
        } finally {
            if (compressedBatch is not null) {
                if (compressedBatch.Capacity <= OutgoingBatchTargetBytes && compressionBuffer is null) {
                    compressedBatch.Clear();
                    compressionBuffer = compressedBatch;
                } else {
                    compressedBatch.Dispose();
                }
            }
            if (markedBatch is not null) {
                CryptographicOperations.ZeroMemory(markedBatch.AsSpan(0, markedBatchLength));
                ArrayPool<byte>.Shared.Return(markedBatch);
            }
        }
    }

    private static ReadOnlyMemory<byte> Decompress(ReadOnlyMemory<byte> compressed, ref byte[]? decompressed) {
        using ProfilerZone decompressZone = Profiler.Zone("Network.DecompressData");
        MemoryStream compressedStream = MemoryMarshal.TryGetArray(compressed, out ArraySegment<byte> segment)
            ? new MemoryStream(segment.Array!, segment.Offset, segment.Count, false)
            : new MemoryStream(compressed.ToArray(), false);
        using (compressedStream)
        using (DeflateStream decompressor = new(compressedStream, CompressionMode.Decompress)) {
            decompressed = ArrayPool<byte>.Shared.Rent(Math.Max(256, Math.Min(compressed.Length, MaximumBatchLength)));
            int length = 0;
            while (length < MaximumBatchLength) {
                if (length == decompressed.Length) {
                    int capacity = decompressed.Length >= MaximumBatchLength / 2
                        ? MaximumBatchLength
                        : decompressed.Length * 2;
                    byte[] expanded = ArrayPool<byte>.Shared.Rent(capacity);
                    decompressed.AsSpan(0, length).CopyTo(expanded);
                    CryptographicOperations.ZeroMemory(decompressed);
                    ArrayPool<byte>.Shared.Return(decompressed);
                    decompressed = expanded;
                }

                int read = decompressor.Read(decompressed.AsSpan(
                    length,
                    Math.Min(decompressed.Length - length, MaximumBatchLength - length)
                ));
                if (read == 0) break;
                length += read;
            }

            if (length == 0) throw new InvalidDataException("Decompressed Bedrock packet batch is empty.");
            if (length == MaximumBatchLength && decompressor.ReadByte() != -1)
                throw new InvalidDataException("Decompressed Bedrock packet batch exceeds the configured limit.");
            return decompressed.AsMemory(0, length);
        }
    }

    private static uint GetPacketId(DataPacket packet) => packetIds.GetOrAdd(packet.GetType(), static type => {
        PacketIdAttribute? attribute = type.GetCustomAttribute<PacketIdAttribute>();
        if (attribute is null) throw new InvalidOperationException($"{type.Name} has no packet ID attribute.");
        return checked((uint)attribute.Id);
    });
}
