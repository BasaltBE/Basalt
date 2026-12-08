using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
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
using BasaltBE.Protocol;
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
    public readonly PacketCompressionAlgorithm CompressionAlgorithm;
    public readonly SerializedPacketPalette SerializedPackets;
    // For now players live here, they will be moved to per world
    private readonly ConcurrentDictionary<NetworkPeer, Player> players = [];
    private readonly ConcurrentQueue<Player> removedPlayers = new();
    private readonly Lock rosterSync = new();
    private readonly ConcurrentDictionary<NetworkPeer, byte> compressionPeers = [];
    private int disposed;
    [ThreadStatic] private static BinaryStream? packetBuffer;

    private readonly ConcurrentDictionary<NetworkPeer, InboundConnection> inbound = [];

    private sealed class InboundConnection {
        internal int Messages;
        internal long Bytes;
        internal int Closed;
        internal bool ProtocolRejected;
    }

    internal sealed class OutgoingPacketQueue : IDisposable {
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
        CompressionAlgorithm = PacketCompression.ParseAlgorithm(server.Properties.Compression);
        transport = new BasaltBE.Network.NetworkServer(options, identity);
        Advertisement = options.Advertisement;
        ResourcePacks = resourcePacks;
        SerializedPackets = new SerializedPacketPalette(this);
        Login = new LoginHandler(this);
        Events.Subscribe(PacketEvents.RequestNetworkSettings, new RequestNetworkSettingsHandler(this).Handle);
        Events.Subscribe(PacketEvents.Login, Login.Handle);
        Events.Subscribe(PacketEvents.ClientCacheStatus, new ClientCacheStatusHandler(this).Handle);
        Events.Subscribe(PacketEvents.ContainerClose, new ContainerCloseHandler().Handle);
        Events.Subscribe(PacketEvents.VirtualContainerClose, new VirtualContainerCloseHandler().Handle);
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
        networkSettingsReply = PreparePacket(
            RequestNetworkSettingsHandler.CreateSettings(CompressionAlgorithm),
            compressionNegotiated: false
        );

        transport.StartPooled(OnMessage);
    }

    internal void SendPacket(Player player, DataPacket packet, bool reliable = true, bool immediate = false) {
        ArgumentNullException.ThrowIfNull(player);
        if (!Volatile.Read(ref player.NetworkConnected))
            throw new PeerDisconnectedException(player.Peer);
        SendPacket(player.Peer, player, packet, true, CompressionAlgorithm,
            reliability: reliable ? DeliveryMode.Reliable : DeliveryMode.Unreliable,
            immediate: immediate);
    }

    internal void SendPacket(Player player, ReadOnlySpan<DataPacket> packets, bool reliable = true, bool immediate = false) {
        if (packets.IsEmpty) throw new ArgumentException("At least one packet is required.", nameof(packets));
        ArgumentNullException.ThrowIfNull(player);
        if (!Volatile.Read(ref player.NetworkConnected))
            throw new PeerDisconnectedException(player.Peer);
        SendPacket(player.Peer, player, null, true, CompressionAlgorithm,
            reliability: reliable ? DeliveryMode.Reliable : DeliveryMode.Unreliable,
            immediate: immediate, packets: packets);
    }

    internal void SendPacket(Player player, DataPacket packet, bool compress, PacketCompressionAlgorithm method) {
        ArgumentNullException.ThrowIfNull(player);
        if (!Volatile.Read(ref player.NetworkConnected))
            throw new PeerDisconnectedException(player.Peer);
        SendPacket(player.Peer, player, packet, compress, method, immediate: true);
    }

    internal void Broadcast(
        DataPacket packet,
        ReadOnlySpan<Player> recipients,
        Player? exclude = null,
        DataPacket? additionalPacket = null,
        bool requireSpawned = true,
        bool reliable = true,
        bool ignoreDisconnected = true
    ) {
        ArgumentNullException.ThrowIfNull(packet);
        if (additionalPacket is null) {
            Broadcast(MemoryMarshal.CreateReadOnlySpan(ref packet, 1), recipients, exclude, requireSpawned, reliable, ignoreDisconnected);
            return;
        }
        ReadOnlySpan<DataPacket> pair = [packet, additionalPacket];
        Broadcast(pair, recipients, exclude, requireSpawned, reliable, ignoreDisconnected);
    }

    internal void Broadcast(
        ReadOnlySpan<DataPacket> packets,
        ReadOnlySpan<Player> recipients,
        Player? exclude = null,
        bool requireSpawned = true,
        bool reliable = true,
        bool ignoreDisconnected = true
    ) {
        if (packets.IsEmpty) throw new ArgumentException("At least one packet is required.", nameof(packets));
        if (recipients.IsEmpty) return;

        int eligibleCount = 0;
        for (int index = 0; index < recipients.Length; index++) {
            Player recipient = recipients[index];
            if (recipient.Disposed || (requireSpawned && !recipient.Spawned) || ReferenceEquals(recipient, exclude))
                continue;
            if (!Volatile.Read(ref recipient.NetworkConnected)) {
                if (!ignoreDisconnected) throw new PeerDisconnectedException(recipient.Peer);
                continue;
            }
            eligibleCount++;
        }
        if (eligibleCount == 0) return;

        using ProfilerZone broadcastZone = Profiler.Zone("Network.Broadcast");
        DeliveryMode reliability = reliable ? DeliveryMode.Reliable : DeliveryMode.Unreliable;
        BinaryStream packetStream = RentPacketStream(MaximumBatchLength);
        try {
            Span<int> frameEnds = packets.Length is > 1 and <= 64 ? stackalloc int[packets.Length] : [];
            int batchLength = WritePacketFrames(packetStream, packets, frameEnds, out int batchStart);
            ReadOnlyMemory<byte> payload = packetStream.Buffer[batchStart..batchLength];

            if (payload.Length > OutgoingBatchTargetBytes && eligibleCount > 1) {
                SendSharedBatch(payload, recipients, exclude, requireSpawned, reliability, ignoreDisconnected);
                return;
            }

            for (int index = 0; index < recipients.Length; index++) {
                Player recipient = recipients[index];
                if (recipient.Disposed || (requireSpawned && !recipient.Spawned) || ReferenceEquals(recipient, exclude))
                    continue;
                using Lock.Scope recipientSync = recipient.Sync.EnterScope();
                if (recipient.Disposed) continue;
                if (!Volatile.Read(ref recipient.NetworkConnected)) {
                    if (!ignoreDisconnected) throw new PeerDisconnectedException(recipient.Peer);
                    continue;
                }
                try {
                    OutgoingPacketQueue queue = recipient.OutgoingPackets ??= new OutgoingPacketQueue();
                    QueueFramedPayload(recipient, queue, payload, packets.Length, frameEnds, reliability);
                } catch (Exception error) when (ignoreDisconnected && error is PeerDisconnectedException or ObjectDisposedException) {
                }
            }
        } finally {
            ReturnPacketStream(packetStream);
        }
    }

    internal bool CompressionNegotiated(NetworkPeer peer) => compressionPeers.ContainsKey(peer);

    internal void SetCompression(NetworkPeer peer) => compressionPeers.TryAdd(peer, 0);

    internal void SendNetworkSettings(NetworkPeer peer) {
        if (networkSettingsReply is { } reply) transport.Send(peer, reply, DeliveryMode.Reliable);
        else SendPacket(peer, RequestNetworkSettingsHandler.CreateSettings(CompressionAlgorithm), compress: false);
    }

    internal byte[] PreparePacket(DataPacket packet, bool compressionNegotiated = true) =>
        PreparePackets(MemoryMarshal.CreateReadOnlySpan(ref packet, 1), compressionNegotiated);

    internal byte[] PreparePackets(ReadOnlySpan<DataPacket> packets, bool compressionNegotiated = true) {
        if (packets.IsEmpty) throw new ArgumentException("At least one packet is required.", nameof(packets));
        BinaryStream batch = RentPacketStream(MaximumBatchLength);
        try {
            int batchLength = WritePacketFrames(batch, packets, [], out int batchStart);
            ReadOnlySpan<byte> payload = batch.Buffer.Span[batchStart..batchLength];
            return compressionNegotiated
                ? PacketCompression.CompressToArray(CompressionAlgorithm, payload, CompressionThreshold)
                : payload.ToArray();
        } finally {
            ReturnPacketStream(batch);
        }
    }

    internal void SendPreparedPacket(Player player, ReadOnlyMemory<byte> payload) {
        ArgumentNullException.ThrowIfNull(player);
        SendPreparedPackets(player, MemoryMarshal.CreateReadOnlySpan(ref payload, 1));
    }

    internal void SendPreparedPackets(Player player, ReadOnlySpan<ReadOnlyMemory<byte>> payloads) {
        if (!Volatile.Read(ref player.NetworkConnected))
            throw new PeerDisconnectedException(player.Peer);

        using Lock.Scope sync = player.Sync.EnterScope();
        if (player.Disposed) throw new ObjectDisposedException(nameof(Player));
        if (player.OutgoingPackets is { } queue) FlushPackets(player, queue);
        foreach (ReadOnlyMemory<byte> payload in payloads)
            transport.Send(player.Peer, payload, DeliveryMode.Reliable);
    }

    internal void FlushPackets(Player player) {
        using ProfilerZone profile = Profiler.Zone("Network.FlushPackets");
        ArgumentNullException.ThrowIfNull(player);
        using Lock.Scope sync = player.Sync.EnterScope();
        if (player.Disposed || player.OutgoingPackets is not { } queue) return;

        FlushPackets(player, queue);
    }

    private void FlushPackets(Player player, OutgoingPacketQueue queue) {
        using ProfilerZone profile = Profiler.Zone("Network.FlushPackets");
        if (queue.Reliable.Length > 0) {
            SendBatch(player.Peer, queue.Reliable.WrittenMemory, true, true,
                CompressionAlgorithm, DeliveryMode.Reliable, queue.Reliable.MarkerFrame);
            queue.Reliable.Clear();
        }
        if (queue.Unreliable.Length > 0) {
            SendBatch(player.Peer, queue.Unreliable.WrittenMemory, true, true,
                CompressionAlgorithm, DeliveryMode.Unreliable, queue.Unreliable.MarkerFrame);
            queue.Unreliable.Clear();
        }
    }

    private void QueuePackets(Player player, OutgoingPacketQueue queue, ReadOnlyMemory<byte> packets, DeliveryMode reliability) {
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
                    CompressionAlgorithm, reliability, pending.MarkerFrame);
                pending.Clear();
            }

            if (packets.Length > batchTargetBytes) {
                SendBatch(player.Peer, packets, true, true,
                    CompressionAlgorithm, reliability);
                return;
            }
        }

        pending.Write(packets.Span);
        if (pending.Length >= batchTargetBytes) {
            SendBatch(player.Peer, pending.WrittenMemory, true, true,
                CompressionAlgorithm, reliability, pending.MarkerFrame);
            pending.Clear();
        }
    }

    internal bool PeerConnected(NetworkPeer peer) =>
        inbound.TryGetValue(peer, out InboundConnection? connection) && Volatile.Read(ref connection.Closed) == 0;

    internal ulong GetQueuedSendBytes(Player player) => transport.GetQueuedSendBytes(player.Peer);

    internal void Disconnect(NetworkPeer peer) => transport.Disconnect(peer);

    internal void RejectProtocol(NetworkPeer peer, int clientVersion) {
        if (inbound.TryGetValue(peer, out InboundConnection? connection))
            Volatile.Write(ref connection.ProtocolRejected, true);

        int minimum = BedrockProtocol.MinimumProtocolVersion;
        int maximum = BedrockProtocol.ProtocolVersion;
        string supported = minimum == maximum ? $"{maximum}" : $"{minimum}–{maximum}";
        Logger.Scoped("Network").Error(
            $"Client protocol {clientVersion} is unsupported. Server protocol: {supported}."
        );

        bool outdatedClient = clientVersion < minimum;
        string message = outdatedClient
            ? $"Update Minecraft to {BedrockProtocol.MinecraftVersion} to join."
            : $"This server requires Minecraft {BedrockProtocol.MinecraftVersion}.";

        SendPacket(peer, new DisconnectPacket {
            Reason = outdatedClient ? DisconnectFailReason.OutdatedClient : DisconnectFailReason.OutdatedServer,
            Message = message,
            FilteredMessage = message
        }, compress: CompressionNegotiated(peer));
    }

    internal void SendPacket(
        NetworkPeer peer,
        DataPacket packet,
        bool compress = true,
        PacketCompressionAlgorithm? method = null
    ) => SendPacket(peer, null, packet, compress, method ?? CompressionAlgorithm);

    internal void AddPlayer(Player player) {
        using ProfilerZone zone = Profiler.Zone("Network.AddPlayer");
        long rosterLength = player.RosterEntrySize;
        foreach (Player existing in players.Values) rosterLength += existing.RosterEntrySize;
        if (players.Count >= 1000 || rosterLength > MaximumBatchLength - 16)
            throw new InvalidDataException("The player list exceeds the supported network payload size.");
        if (!players.TryAdd(player.Peer, player)) throw new InvalidDataException("Peer already has a Bedrock player.");
        Volatile.Write(ref player.NetworkConnected, true);

        try {
            player.World.AddPlayer(player);
        } catch {
            Volatile.Write(ref player.NetworkConnected, false);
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

        Volatile.Write(ref player.NetworkConnected, false);
        using (player.Sync.EnterScope()) {
            player.OutgoingPackets?.Dispose();
            player.OutgoingPackets = null;
        }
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
            List<Player> listedRecipients = [];
            foreach (Player recipient in currentPlayers) {
                using Lock.Scope tickSync = recipient.TickSync.EnterScope();
                if (!recipient.Listed || recipient.Disposed) continue;
                try {
                    recipient.GetTrait<Entities.Traits.PlayerChunkRenderingTrait>()?.RemoveEntity(removed);
                    listedRecipients.Add(recipient);
                } catch (Exception error) when (error is PeerDisconnectedException or ObjectDisposedException) {
                    // Remaining ppl still need the removal.
                }
            }
            if (listedRecipients.Count > 0)
                Broadcast(removal, CollectionsMarshal.AsSpan(listedRecipients), requireSpawned: false);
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
        Broadcast(addition, existing, requireSpawned: false);
    }

    public void Dispose() {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;

        using ProfilerZone zone = Profiler.Zone("Network.Dispose");
        transport.Dispose();
        Login.Dispose();
        foreach (NetworkPeer peer in players.Keys) RemovePlayer(peer);
        removedPlayers.Clear();
        compressionPeers.Clear();
        inbound.Clear();
    }

    internal bool OnMessage(NetworkEvent message) {
        if (message.Type == NetworkEventType.Connected) {
            if (inbound.Count >= 4096) transport.Disconnect(message.Peer);
            else inbound.TryAdd(message.Peer, new InboundConnection());
            return false;
        }
        if (!Server.Started) {
            ProcessMessage(message);
            return false;
        }
        if (!inbound.TryGetValue(message.Peer, out InboundConnection? connection) ||
            Volatile.Read(ref connection.Closed) != 0)
            return false;
        var world = players.TryGetValue(message.Peer, out Player? player) ? player.World : Server.GetWorld();
        if (message.Type == NetworkEventType.Disconnected) {
            Interlocked.Exchange(ref connection.Closed, 1);
            world.Enqueue(message);
            return false;
        }
        if (Volatile.Read(ref connection.ProtocolRejected)) return false;

        int length = message.Payload.Length;
        int messages = Interlocked.Increment(ref connection.Messages);
        long bytes = Interlocked.Add(ref connection.Bytes, length);
        if (messages <= 256 && bytes <= MaximumBatchLength * 2L &&
            world.Enqueue(message, takePooledOwnership: true))
            return true;
        Interlocked.Decrement(ref connection.Messages);
        Interlocked.Add(ref connection.Bytes, -length);
        if (Interlocked.Exchange(ref connection.Closed, 1) == 0) {
            Logger.Scoped("Network").Warn("Disconnecting peer: inbound queue limit reached.");
            world.Enqueue(new NetworkEvent(NetworkEventType.Disconnected, message.Peer, message.Delivery, default));
            transport.Disconnect(message.Peer);
        }
        return false;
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
        InboundConnection? connection = player is null ? inbound.GetValueOrDefault(message.Peer) : null;
        if (connection is not null && Volatile.Read(ref connection.ProtocolRejected)) return;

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
                if (marker == unchecked((byte)PacketCompressionAlgorithm.None)) {
                    batch = payload[1..];
                } else if (marker is (byte)PacketCompressionAlgorithm.Snappy or (byte)PacketCompressionAlgorithm.ZLib) {
                    using ProfilerZone decompressZone = Profiler.Zone("Network.Decompress");
                    long started = owner is null ? 0 : Stopwatch.GetTimestamp();
                    try {
                        batch = PacketCompression.Decompress(
                            (PacketCompressionAlgorithm)marker,
                            payload[1..],
                            MaximumBatchLength,
                            out decompressed
                        );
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

                if (player is null) {
                    if (connection is not null && Volatile.Read(ref connection.ProtocolRejected)) break;
                    player = players.GetValueOrDefault(message.Peer);
                }
                else if (!Volatile.Read(ref player.NetworkConnected)) break;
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
                $"(compression: {(compressionNegotiated ? CompressionAlgorithm.ToString() : "not negotiated")}, " +
                $"{packetData}, payload prefix: {Convert.ToHexString(payloadPrefix)})."
            );
        } finally {
            if (decompressed is not null)
                ArrayPool<byte>.Shared.Return(decompressed);
        }
    }

    private void SendPacket(
        NetworkPeer peer,
        Player? player,
        DataPacket? packet,
        bool compress,
        PacketCompressionAlgorithm method,
        DeliveryMode reliability = DeliveryMode.Reliable,
        int packetBufferCapacity = MaximumBatchLength,
        bool immediate = false,
        ReadOnlySpan<DataPacket> packets = default
    ) {
        using ProfilerZone sendZone = Profiler.Zone("Network.SendPacket");
        if (packet is null && packets.IsEmpty) throw new ArgumentException("At least one packet is required.", nameof(packet));
        if (packet is not null && !packets.IsEmpty)
            throw new ArgumentException("Send either one packet or a packet span.", nameof(packets));

        ReadOnlySpan<DataPacket> span = packet is not null ? MemoryMarshal.CreateReadOnlySpan(ref packet, 1) : packets;
        using Lock.Scope sync = player is null ? default : player.Sync.EnterScope();
        if (player?.Disposed == true) throw new ObjectDisposedException(nameof(Player));
        BinaryStream packetStream = RentPacketStream(packetBufferCapacity);
        try {
            bool queueForPlayer = player is not null && compress &&
                method == CompressionAlgorithm && !immediate;
            Span<int> frameEnds = queueForPlayer && span.Length is > 1 and <= 64
                ? stackalloc int[span.Length]
                : [];
            int batchLength = WritePacketFrames(packetStream, span, frameEnds, out int batchStart);
            ReadOnlyMemory<byte> payload = packetStream.Buffer[batchStart..batchLength];
            if (player is not null && queueForPlayer) {
                OutgoingPacketQueue queue = player.OutgoingPackets ??= new OutgoingPacketQueue();
                QueueFramedPayload(player, queue, payload, span.Length, frameEnds, reliability);
            } else {
                if (player is not null && player.OutgoingPackets is { } queue)
                    FlushPackets(player, queue);
                Memory<byte> markerFrame = batchStart > 0 ? packetStream.Buffer[(batchStart - 1)..batchLength] : default;
                SendBatch(peer, payload, player is not null || CompressionNegotiated(peer), compress, method,
                    reliability, markerFrame);
            }
        } finally {
            ReturnPacketStream(packetStream);
        }
    }

    private void QueueFramedPayload(
        Player player,
        OutgoingPacketQueue queue,
        ReadOnlyMemory<byte> payload,
        int packetCount,
        ReadOnlySpan<int> frameEnds,
        DeliveryMode reliability
    ) {
        if (!frameEnds.IsEmpty) {
            int frameStart = 0;
            foreach (int frameEnd in frameEnds) {
                QueuePackets(player, queue, payload[frameStart..frameEnd], reliability);
                frameStart = frameEnd;
            }
        } else if (packetCount > 1) {
            int offset = 0;
            BinaryReader reader = new(payload.Span, ref offset);
            while (reader.Remaining > 0) {
                int frameOffset = offset;
                uint packetLength = reader.ReadVarUInt();
                if (packetLength == 0 || packetLength > reader.Remaining)
                    throw new InvalidDataException("The serialized packet batch is invalid.");
                offset += checked((int)packetLength);
                QueuePackets(player, queue, payload.Slice(frameOffset, offset - frameOffset), reliability);
            }
        } else {
            QueuePackets(player, queue, payload, reliability);
        }
    }

    private void SendSharedBatch(
        ReadOnlyMemory<byte> payload,
        ReadOnlySpan<Player> recipients,
        Player? exclude,
        bool requireSpawned,
        DeliveryMode reliability,
        bool ignoreDisconnected
    ) {
        NetworkPeer[]? rentedPeers = recipients.Length > 64 ? ArrayPool<NetworkPeer>.Shared.Rent(recipients.Length) : null;
        Span<NetworkPeer> peerBuffer = rentedPeers is not null ? rentedPeers : stackalloc NetworkPeer[recipients.Length];
        byte[]? wireBuffer = null;
        try {
            int peerCount = 0;
            for (int index = 0; index < recipients.Length; index++) {
                Player recipient = recipients[index];
                if (recipient.Disposed || (requireSpawned && !recipient.Spawned) || ReferenceEquals(recipient, exclude))
                    continue;
                using Lock.Scope recipientSync = recipient.Sync.EnterScope();
                if (recipient.Disposed) continue;
                if (!Volatile.Read(ref recipient.NetworkConnected)) {
                    if (!ignoreDisconnected) throw new PeerDisconnectedException(recipient.Peer);
                    continue;
                }
                try {
                    if (recipient.OutgoingPackets is { } queue) FlushPackets(recipient, queue);
                    peerBuffer[peerCount++] = recipient.Peer;
                } catch (Exception error) when (ignoreDisconnected && error is PeerDisconnectedException or ObjectDisposedException) {
                }
            }
            if (peerCount == 0) return;

            int written = 0;
            bool compressed = false;
            using (Profiler.Zone("Network.CompressPacket")) {
                if (CompressionAlgorithm is PacketCompressionAlgorithm.Snappy or PacketCompressionAlgorithm.ZLib &&
                    payload.Length >= CompressionThreshold) {
                    int maxLen = PacketCompression.GetMaxCompressedLength(CompressionAlgorithm, payload.Length);
                    wireBuffer = ArrayPool<byte>.Shared.Rent(maxLen + 1);
                    compressed = PacketCompression.TryCompress(CompressionAlgorithm, payload.Span, wireBuffer.AsSpan(1, maxLen), out written);
                }

                if (!compressed) {
                    int required = payload.Length + 2;
                    if (wireBuffer is null || wireBuffer.Length < required) {
                        if (wireBuffer is not null) ArrayPool<byte>.Shared.Return(wireBuffer);
                        wireBuffer = ArrayPool<byte>.Shared.Rent(required);
                    }
                    wireBuffer[1] = unchecked((byte)PacketCompressionAlgorithm.None);
                    payload.Span.CopyTo(wireBuffer.AsSpan(2));
                    written = payload.Length + 1;
                }
            }

            using ProfilerZone transportZone = Profiler.Zone("Network.TransportSend");
            byte[] owned = wireBuffer!;
            wireBuffer = null;
            transport.SendShared(peerBuffer[..peerCount], owned, 1, written, reliability);
        } finally {
            if (wireBuffer is not null) ArrayPool<byte>.Shared.Return(wireBuffer);
            if (rentedPeers is not null) ArrayPool<NetworkPeer>.Shared.Return(rentedPeers);
        }
    }

    private void SendBatch(
        NetworkPeer peer,
        ReadOnlyMemory<byte> payload,
        bool compressionNegotiated,
        bool compress,
        PacketCompressionAlgorithm method,
        DeliveryMode reliability,
        Memory<byte> markerFrame = default
    ) {
        byte[]? markedBatch = null;
        byte[]? rentedCompressed = null;
        try {
            if (compressionNegotiated && compress) {
                if (method is PacketCompressionAlgorithm.Snappy or PacketCompressionAlgorithm.ZLib &&
                    payload.Length >= CompressionThreshold) {
                    int maxLen = PacketCompression.GetMaxCompressedLength(method, payload.Length);
                    rentedCompressed = ArrayPool<byte>.Shared.Rent(maxLen + 1);
                    bool tryCompressed;
                    int written;
                    using (Profiler.Zone("Network.CompressPacket")) {
                        tryCompressed = PacketCompression.TryCompress(method, payload.Span, rentedCompressed.AsSpan(1, maxLen), out written);
                    }

                    if (tryCompressed) {
                        using ProfilerZone transportZone = Profiler.Zone("Network.TransportSend");
                        byte[] owned = rentedCompressed;
                        rentedCompressed = null;
                        transport.SendOwned(peer, owned, 1, written, reliability);
                        return;
                    }
                }

                if (markerFrame.IsEmpty) {
                    int markedBatchLength = payload.Length + 1;
                    markedBatch = ArrayPool<byte>.Shared.Rent(markedBatchLength);
                    markerFrame = markedBatch.AsMemory(0, markedBatchLength);
                    payload.Span.CopyTo(markerFrame.Span[1..]);
                }
                markerFrame.Span[0] = unchecked((byte)PacketCompressionAlgorithm.None);
                payload = markerFrame;
            }

            using ProfilerZone sendZone = Profiler.Zone("Network.TransportSend");
            transport.Send(peer, payload, reliability);
        } finally {
            if (rentedCompressed is not null)
                ArrayPool<byte>.Shared.Return(rentedCompressed);
            if (markedBatch is not null)
                ArrayPool<byte>.Shared.Return(markedBatch);
        }
    }

    private static BinaryStream RentPacketStream(int capacity) {
        BinaryStream? stream = packetBuffer;
        packetBuffer = null;
        if (stream is not null && stream.Buffer.Length < capacity) {
            ((IDisposable)stream).Dispose();
            stream = null;
        }
        stream ??= BinaryStream.Rent(capacity);
        stream.Offset = 0;
        return stream;
    }

    private static void ReturnPacketStream(BinaryStream stream) {
        stream.Offset = 0;
        if (packetBuffer is null && stream.Buffer.Length <= MaximumBatchLength) packetBuffer = stream;
        else ((IDisposable)stream).Dispose();
    }

    private static int WritePacketFrames(
        BinaryStream stream,
        ReadOnlySpan<DataPacket> packets,
        Span<int> frameEnds,
        out int start
    ) {
        int batchLength = 0;
        start = 0;
        for (int index = 0; index < packets.Length; index++) {
            DataPacket packet = packets[index];
            if (batchLength > MaximumBatchLength - 5)
                throw new InvalidDataException("Bedrock packet batch exceeds the configured limit.");
            int bodyOffset = batchLength + 5;
            stream.Offset = bodyOffset;
            using (Profiler.Zone("Network.SerializePacket")) {
                BinaryWriter writer = stream.GetWriter();
                writer.WriteVarUInt(GetPacketId(packet));
                packet.Serialize(ref writer);
            }
            int packetLength = stream.Offset - bodyOffset;
            if (packetLength > MaximumBatchLength - batchLength - 5)
                throw new InvalidDataException("Bedrock packet batch exceeds the configured limit.");
            Logger.Scoped("Network").Debug(
                $"Sending Bedrock packet ({packet.GetType().Name}, {packetLength} bytes)."
            );

            if (packets.Length == 1) {
                int prefixLength = (System.Numerics.BitOperations.Log2((uint)packetLength) / 7) + 1;
                start = bodyOffset - prefixLength;
                int prefixOffset = start;
                BinaryWriter prefixWriter = new(stream.Buffer.Span, ref prefixOffset);
                prefixWriter.WriteVarUInt((uint)packetLength);
                return stream.Offset;
            }

            int frameOffset = batchLength;
            BinaryWriter batchWriter = new(stream.Buffer.Span, ref frameOffset);
            batchWriter.WriteVarUInt((uint)packetLength);
            stream.Buffer.Span.Slice(bodyOffset, packetLength).CopyTo(stream.Buffer.Span[frameOffset..]);
            batchLength = frameOffset + packetLength;
            if (!frameEnds.IsEmpty) frameEnds[index] = batchLength;
        }

        stream.Offset = batchLength;
        return batchLength;
    }

    private static uint GetPacketId(DataPacket packet) {
        Type type = packet.GetType();
        if (packetIds.TryGetValue(type, out uint id)) return id;
        return packetIds.GetOrAdd(type, static packetType => {
            PacketIdAttribute? attribute = packetType.GetCustomAttribute<PacketIdAttribute>();
            if (attribute is null) throw new InvalidOperationException($"{packetType.Name} has no packet ID attribute.");
            return checked((uint)attribute.Id);
        });
    }
}
