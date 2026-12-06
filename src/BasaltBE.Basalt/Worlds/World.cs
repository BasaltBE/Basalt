using System.Diagnostics;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using BasaltBE.Network.Enums;
using BasaltBE.Network.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Warmup;
using BasaltBE.Basalt.Events;
using BasaltBE.Basalt.Events.Worlds;
using BasaltBE.Basalt.LootTables;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Basalt.Worlds.Types;
using BasaltBE.Basalt.Worlds.Providers;
using BasaltBE.Basalt.Worlds.Providers.Types;
using BasaltBE.Logging;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Types;
using BasaltBE.Protocol.Packets;

namespace BasaltBE.Basalt.Worlds;

[Warmup]
public sealed class World : IDisposable {
    internal long ChunkSendBudgetRemaining;
    readonly Lock playersSync = new();
    readonly Dictionary<string, Player> playersByUsername = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Player> playersByXuid = new(StringComparer.Ordinal);
    readonly ChunkGeneratorRegistry generators;
    readonly ChunkGenerationService generationService;
    readonly bool ownsGenerationService;
    readonly WorldProviderService? storage;
    EventEmitter? events;
    internal Server? Server;
    internal int OwnerThread;
    internal bool Started;
    internal long GameTime;
    readonly ConcurrentQueue<(NetworkEvent Message, byte[]? Buffer)> inbound = new();
    readonly Dictionary<uint, (int Count, long Total, long Maximum)> inboundPackets = [];
    internal long InboundDecompression;
    long queuedBytes;
    int queuedMessages;
    Player[] autosavePlayers = [];
    int autosavePlayerIndex;
    int autosaveRequest;
    internal int AutosaveRequested;
    internal int AutosaveCompleted;
    internal long AutosaveFinished;

    int initialization;
    internal ulong TickValue;

    public readonly Vec3 SpawnPosition = new() { X = 0.5f, Y = -57, Z = 0.5f };
    public readonly string Identifier;
    public readonly GameRules GameRules;
    public readonly LootTableManager LootTables;
    public readonly TickMetrics Ticks = new();
    public WorldStorageMetrics StorageMetrics => storage?.Metrics ?? default;
    private readonly Dictionary<string, Dimension> dimensions = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, Dimension> dimensionSnapshot;
    private Dimension[] dimensionList = [];
    public IReadOnlyDictionary<string, Dimension> Dimensions => Volatile.Read(ref dimensionSnapshot);
    public bool Initialized => Volatile.Read(ref initialization) == 2;

    public World(
        string identifier,
        ChunkGeneratorRegistry generators,
        int workerCount = 4,
        int queueCapacity = 1024,
        LootTableManager? lootTables = null,
        IWorldProvider? provider = null
    ) : this(identifier, generators, null, lootTables, workerCount, queueCapacity, provider) { }

    internal World(
        string identifier,
        ChunkGeneratorRegistry generators,
        ChunkGenerationService? generationService,
        LootTableManager? lootTables,
        int workerCount = 4,
        int queueCapacity = 1024,
        IWorldProvider? provider = null
    ) {
        ArgumentException.ThrowIfNullOrEmpty(identifier);
        ArgumentNullException.ThrowIfNull(generators);
        dimensionSnapshot = new ReadOnlyDictionary<string, Dimension>(new Dictionary<string, Dimension>(dimensions, StringComparer.OrdinalIgnoreCase));
        Identifier = identifier;
        GameRules = new GameRules(this, (provider as IWorldDataProvider)?.ReadWorldData());
        this.generators = generators;
        LootTables = lootTables ?? new LootTableManager();
        ownsGenerationService = generationService is null;
        this.generationService = generationService ?? new ChunkGenerationService(workerCount, queueCapacity);
        storage = provider is null ? null : new WorldProviderService(provider);
    }

    internal WorldProviderService? Storage => storage;

    internal void Initialize(Action<World> configure, EventEmitter events) {
        if (Interlocked.CompareExchange(ref initialization, 1, 0) != 0)
            throw new InvalidOperationException($"World '{Identifier}' initialization has already started.");

        this.events = events;
        configure(this);
        if (Dimensions.Count == 0) throw new InvalidOperationException($"World '{Identifier}' requires at least one dimension.");

        Volatile.Write(ref initialization, 2);
        if (events.HasSubscribers<WorldInitializeEvent>()) events.Emit(new WorldInitializeEvent(this));
    }

    public Dimension? GetDimension(string identifier) => Dimensions.GetValueOrDefault(identifier);

    public Dimension? GetDimension(DimensionType type) {
        foreach (Dimension dimension in Volatile.Read(ref dimensionList)) {
            if (dimension.Type == type) return dimension;
        }

        return null;
    }

    public Dimension CreateDimension(string identifier) =>
        CreateDimension(identifier, Dimension.GetDimensionType(identifier));

    public Dimension CreateDimension(string identifier, string generatorIdentifier) =>
        CreateDimension(identifier, Dimension.GetDimensionType(identifier), generatorIdentifier);

    public Dimension CreateDimension(string identifier, DimensionType type) =>
        CreateDimension(identifier, type, generators.CreateDefault());

    public Dimension CreateDimension(string identifier, DimensionType type, string generatorIdentifier) =>
        CreateDimension(identifier, type, generators.Create(generatorIdentifier));

    public Dimension CreateDimension(string identifier, CustomDimensionDefinition definition) =>
        CreateDimension(identifier, DimensionType.Undefined, generators.CreateDefault(), definition);

    public Dimension CreateDimension(string identifier, CustomDimensionDefinition definition, string generatorIdentifier) =>
        CreateDimension(identifier, DimensionType.Undefined, generators.Create(generatorIdentifier), definition);

    Dimension CreateDimension(
        string identifier,
        DimensionType type,
        IChunkGenerator generator,
        CustomDimensionDefinition? customDefinition = null
    ) {
        ArgumentException.ThrowIfNullOrEmpty(identifier);
        if (customDefinition is null && type is not (DimensionType.Overworld or DimensionType.Nether or DimensionType.TheEnd))
            throw new ArgumentOutOfRangeException(nameof(type));
        if (customDefinition is not null && Server?.CustomDimensions.Contains(customDefinition) != true)
            throw new ArgumentException("Custom dimension definition is not registered with this server.", nameof(customDefinition));
        if (Started) CheckOwnership();

        if (Dimensions.ContainsKey(identifier)) {
            throw new InvalidOperationException($"Dimension '{identifier}' already exists in world '{Identifier}'.");
        }

        Dimension dimension = customDefinition is null
            ? new Dimension(identifier, type, generator, generationService)
            : new Dimension(identifier, customDefinition, generator, generationService);
        dimension.PrimaryStorageDimension = !dimensions.Values.Any(existing => existing.Type == type);
        if (dimension.PrimaryStorageDimension && type == DimensionType.Overworld) {
            dimension.SpawnPosition.X = SpawnPosition.X;
            dimension.SpawnPosition.Y = SpawnPosition.Y;
            dimension.SpawnPosition.Z = SpawnPosition.Z;
        }
        dimension.Events = events;
        dimension.World = this;
        dimension.SimulationRadius = Server?.Properties.TickDistance ?? 4;
        dimensions.Add(identifier, dimension);
        Volatile.Write(ref dimensionList, dimensions.Values.ToArray());
        Volatile.Write(ref dimensionSnapshot,
            new ReadOnlyDictionary<string, Dimension>(new Dictionary<string, Dimension>(dimensions, StringComparer.OrdinalIgnoreCase)));
        return dimension;
    }

    public void SetSpawn(BlockPos position) {
        ArgumentNullException.ThrowIfNull(position);
        CheckOwnership();
        Dimension dimension = GetDimension(DimensionType.Overworld)
            ?? throw new InvalidOperationException("The world has no overworld dimension.");
        if (Math.Abs((long)position.X) > 30_000_000 || Math.Abs((long)position.Z) > 30_000_000 ||
            position.Y < dimension.MinimumY || position.Y > dimension.MaximumY)
            throw new ArgumentOutOfRangeException(nameof(position));

        SpawnPosition.X = dimension.SpawnPosition.X = position.X + 0.5f;
        SpawnPosition.Y = dimension.SpawnPosition.Y = position.Y;
        SpawnPosition.Z = dimension.SpawnPosition.Z = position.Z + 0.5f;

        SetSpawnPositionPacket packet = new() {
            SpawnType = SpawnPositionType.World,
            Position = new BlockPos { X = position.X, Y = position.Y, Z = position.Z },
            DimensionId = dimension.RuntimeId
        };
        foreach (Dimension current in Dimensions.Values) {
            ReadOnlySpan<Player> currentPlayers = current.GetPlayers();
            if (!currentPlayers.IsEmpty)
                Server?.Network.Broadcast(packet, currentPlayers, requireSpawned: false, ignoreDisconnected: false);
        }
    }

    public void AddPlayer(Player player) {
        CheckOwnership();
        lock (playersSync) {
            if (playersByXuid.ContainsKey(player.Xuid) || playersByUsername.ContainsKey(player.Username)) {
                throw new InvalidOperationException("A player with the same XUID or username is already in the world.");
            }

            playersByXuid.Add(player.Xuid, player);
            playersByUsername.Add(player.Username, player);
            player.Dimension.AddPlayer(player);
        }
    }

    public Player? GetPlayer(string username) {
        lock (playersSync)
            return playersByUsername.GetValueOrDefault(username);
    }

    public Player? GetPlayerByXuid(string xuid) {
        lock (playersSync)
            return playersByXuid.GetValueOrDefault(xuid);
    }

    public void RemovePlayer(Player player) {
        CheckOwnership();
        lock (playersSync) {
            if (playersByXuid.TryGetValue(player.Xuid, out Player? byXuid) && ReferenceEquals(byXuid, player))
                playersByXuid.Remove(player.Xuid);
            if (playersByUsername.TryGetValue(player.Username, out Player? byUsername) && ReferenceEquals(byUsername, player))
                playersByUsername.Remove(player.Username);
            player.Dimension.RemovePlayer(player);
        }
    }

    internal bool Enqueue(NetworkEvent message, bool takePooledOwnership = false) {
        if (message.Type == NetworkEventType.Disconnected) {
            inbound.Enqueue((message with { PooledBuffer = null }, null));
            return true;
        }
        int length = message.Payload.Length;
        if (Interlocked.Increment(ref queuedMessages) > 4096) {
            Interlocked.Decrement(ref queuedMessages);
            return false;
        }
        if (Interlocked.Add(ref queuedBytes, length) > 16 * 1024 * 1024) {
            Interlocked.Add(ref queuedBytes, -length);
            Interlocked.Decrement(ref queuedMessages);
            return false;
        }
        if (takePooledOwnership && message.PooledBuffer is { } owned) {
            inbound.Enqueue((message with { PooledBuffer = null }, owned));
            return true;
        }
        byte[] buffer = ArrayPool<byte>.Shared.Rent(length);
        message.Payload.Span.CopyTo(buffer);
        inbound.Enqueue((message with { Payload = buffer.AsMemory(0, length), PooledBuffer = null }, buffer));
        return true;
    }

    internal void CheckOwnership() {
        if (Started && Environment.CurrentManagedThreadId != OwnerThread && Server?.Gameplay.IsWriteLockHeld != true)
            throw new InvalidOperationException("Gameplay state belongs to another tick thread.");
    }

    internal void RecordInboundPacket(uint id, long elapsed) {
        if (!inboundPackets.TryGetValue(id, out var timing) && inboundPackets.Count >= 128) return;

        inboundPackets[id] = (timing.Count + 1, timing.Total + elapsed, Math.Max(timing.Maximum, elapsed));
    }

    public void Tick() {
        CheckOwnership();

        long start = Stopwatch.GetTimestamp();
        using TickMetrics.TickScope timing = Ticks.Begin(start);
        using ProfilerZone zone = Profiler.Zone("World.Tick");
        TickValue++;
        if (GameTime < long.MaxValue) GameTime++;
        if (Server?.Network.Login is { HasCompletions: true } login) {
            using (TickMetrics.Measure(TickPhase.Login)) login.ProcessCompletions(this);
        }

        if (!inbound.IsEmpty) {
            using TickMetrics.PhaseScope inboundTiming = TickMetrics.Measure(TickPhase.Inbound);
            using ProfilerZone inboundProfile = Profiler.Zone("World.ProcessInbound");
            long inboundStarted = Stopwatch.GetTimestamp();
            long ingressDeadline = inboundStarted + Stopwatch.Frequency / 250;
            inboundPackets.Clear();
            InboundDecompression = 0;
            int batches = 0;
            long disconnectTime = 0;
            for (int count = 0;
                 count < 256 && Stopwatch.GetTimestamp() < ingressDeadline && inbound.TryDequeue(out var entry);
                 count++) {
                batches++;
                bool disconnected = entry.Message.Type == NetworkEventType.Disconnected;
                long disconnectStarted = disconnected ? Stopwatch.GetTimestamp() : 0;
                try {
                    Server!.Network.ProcessMessage(entry.Message, this);
                } finally {
                    if (disconnected) disconnectTime += Stopwatch.GetTimestamp() - disconnectStarted;
                    if (entry.Buffer is not null) {
                        Server!.Network.ReleaseInbound(entry.Message);
                        Interlocked.Add(ref queuedBytes, -entry.Message.Payload.Length);
                        Interlocked.Decrement(ref queuedMessages);
                        ArrayPool<byte>.Shared.Return(entry.Buffer, clearArray: false);
                    }
                }
            }

            double elapsed = Stopwatch.GetElapsedTime(inboundStarted).TotalMilliseconds;
            if (elapsed >= 20) {
                double scale = 1000.0 / Stopwatch.Frequency;
                var packets = inboundPackets.OrderByDescending(entry => entry.Value.Total).Take(5);
                string breakdown = string.Join(", ", packets.Select(entry => FormattableString.Invariant(
                    $"{Server!.Network.Events.PacketName(entry.Key)} (0x{entry.Key:X}, count: {entry.Value.Count}, total: {entry.Value.Total * scale:F3} ms, max: {entry.Value.Maximum * scale:F3} ms)"
                )));
                long packetTime = inboundPackets.Values.Sum(packet => packet.Total);
                double other = Math.Max(0, elapsed - (packetTime + InboundDecompression + disconnectTime) * scale);
                Logger.Scoped("Network").Warn(FormattableString.Invariant(
                    $"Slow inbound tick in {Identifier} ({elapsed:F3} ms, batches: {batches}, decompress: {InboundDecompression * scale:F3} ms, disconnect: {disconnectTime * scale:F3} ms, other: {other:F3} ms)"
                    ) + (breakdown.Length == 0 ? "" : $"\n  Packets by total time ({breakdown})"));
            }
        }

        ChunkSendBudgetRemaining = Stopwatch.Frequency * Dimension.ChunkSendBudgetMilliseconds / 1000;
        foreach (Dimension dimension in Volatile.Read(ref dimensionList)) dimension.Tick();

        if (Server is { } server) {
            int requested = Volatile.Read(ref AutosaveRequested);
            if (requested != autosaveRequest || autosaveRequest != Volatile.Read(ref AutosaveCompleted)) {
                using TickMetrics.PhaseScope autosaveTiming = TickMetrics.Measure(TickPhase.Autosave);
                using ProfilerZone autosaveProfile = Profiler.Zone("World.Autosave");
                if (requested != autosaveRequest) {
                    autosaveRequest = requested;
                    foreach (Dimension dimension in Volatile.Read(ref dimensionList)) dimension.QueueEntitySaves();
                    if (storage is { SupportsWorldData: true } && !GameRules.Save())
                        Logger.Scoped("Storage").Warn($"Could not queue world data save for {Identifier}; provider queue is full.");
                    if (storage is not null && !storage.Flush(Identifier))
                        Logger.Scoped("Storage").Warn($"Could not queue autosave flush for world {Identifier}; provider queue is full.");

                    List<Player> snapshot = [];
                    foreach (Dimension dimension in Volatile.Read(ref dimensionList))
                        foreach (Player player in dimension.GetPlayers()) snapshot.Add(player);
                    autosavePlayers = snapshot.ToArray();
                    autosavePlayerIndex = 0;
                }

                if (autosavePlayerIndex < autosavePlayers.Length) {
                    long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 1000;
                    do {
                        Player player = autosavePlayers[autosavePlayerIndex++];
                        if (!player.Disposed) server.PlayerData.Save(player, autosave: true);
                    } while (autosavePlayerIndex < autosavePlayers.Length && Stopwatch.GetTimestamp() < deadline);
                }

                if (autosaveRequest != Volatile.Read(ref AutosaveCompleted) && autosavePlayerIndex == autosavePlayers.Length) {
                    autosavePlayers = [];
                    autosavePlayerIndex = 0;
                    AutosaveFinished = Stopwatch.GetTimestamp();
                    Volatile.Write(ref AutosaveCompleted, autosaveRequest);
                }
            }
        }

        Ticks.Record(start);
    }

    public void Dispose() {
        foreach (Dimension dimension in Dimensions.Values) {
            if (!dimension.FlushStorage()) Logger.Scoped("Storage").Error($"World {Identifier} closed with unsaved world changes.");
        }
        if (storage is { SupportsWorldData: true } && !GameRules.Save())
            Logger.Scoped("Storage").Warn($"Could not queue world data save for {Identifier}; provider queue is full.");
        storage?.Dispose();
        if (ownsGenerationService) generationService.Dispose();
        while (inbound.TryDequeue(out var entry)) {
            if (entry.Buffer is not null) ArrayPool<byte>.Shared.Return(entry.Buffer, clearArray: false);
        }
    }
}
