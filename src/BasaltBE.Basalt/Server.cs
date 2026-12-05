using System.Diagnostics;
using System.Net;
using BasaltBE.Basalt.Blocks.BlockActors;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Commands;
using BasaltBE.Basalt.Crafting;
using BasaltBE.Basalt.Entities.Experience;
using BasaltBE.Basalt.Entities.Permissions;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Events.Server;
using BasaltBE.Basalt.Events;
using BasaltBE.Basalt.Items.Enchantments;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.LootTables;
using BasaltBE.Basalt.Network.ResourcePacks;
using BasaltBE.Basalt.Network;
using BasaltBE.Basalt.PlayerData;
using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Properties;
using BasaltBE.Basalt.Warmup;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Basalt.Worlds.Features;
using BasaltBE.Basalt.Worlds.Providers;
using BasaltBE.Basalt.Worlds.Structures;
using BasaltBE.Basalt.Worlds.Ticking;
using BasaltBE.Basalt.Worlds;
using BasaltBE.Logging;
using BasaltBE.Network.Types;
using BasaltBE.Network;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol;

namespace BasaltBE.Basalt;

public sealed class Server : IDisposable {
    private static readonly ScopedLogger Log = Logger.Scoped("DedicatedServer");

    public readonly ServerProperties Properties;
    public readonly NetworkManager Network;
    public readonly EventEmitter Events = new();
    public readonly CommandRegistry Commands;
    public readonly PermissionStore Permissions;
    internal readonly PlayerDataStore PlayerData;

    public readonly ChunkGeneratorRegistry Generators = new();
    public readonly CustomDimensionRegistry CustomDimensions;
    public readonly WorldProviderRegistry Providers = new();
    public readonly StructureRegistry Structures = new();
    public readonly FeatureRegistry Features = new();
    public readonly FeatureRuleRegistry FeatureRules = new();

    public readonly LootTableManager LootTables = new();
    public readonly ExperienceDropManager ExperienceDrops = new();
    public readonly EnchantmentRegistry Enchantments = new();
    public readonly ItemRegistry Items = new();
    public readonly BlockRegistry Blocks;
    public readonly EntityRegistry Entities = new();
    public readonly BlockActorRegistry BlockActors = new();

    private readonly List<World> worlds = [];
    private IReadOnlyList<World> worldSnapshot = Array.AsReadOnly(Array.Empty<World>());
    public IReadOnlyList<World> Worlds => Volatile.Read(ref worldSnapshot);

    private int stopping;
    private int disposed;
    internal bool Started;
    public bool Stopping => Volatile.Read(ref stopping) != 0;

    internal readonly ReaderWriterLockSlim Gameplay = new();
    private int coordinatorThread;
    private WorldTickWorker[] workers = [];
    private ChunkGenerationService? generation;
    internal ulong TickValue;
    public readonly TickMetrics Ticks = new();

    IReadOnlyList<World> autosaveWorlds = [];
    long autosaveStarted;
    ulong nextAutosaveTick;
    int autosaveRequest;

    public Server(ServerProperties properties, IServerIdentity? identity = null, PermissionStore? permissions = null) {
        Blocks = new BlockRegistry(this);
        Commands = new CommandRegistry(this);
        CustomDimensions = new CustomDimensionRegistry(this);
        Permissions = permissions ?? new PermissionStore();
        Properties = properties;
        ArgumentException.ThrowIfNullOrWhiteSpace(Properties.DefaultWorldName);

        Network = new NetworkManager(this, new NetworkServerOptions {
            Advertisement = new ServerAdvertisement {
                Name = Properties.ServerName,
                Protocol = BedrockProtocol.ProtocolVersion,
                Version = BedrockProtocol.MinecraftVersion,
                Level = Properties.LevelName,
                MaxPlayers = Properties.MaxPlayers
            },
            HttpAddress = new IPEndPoint(IPAddress.Any, Properties.ServerPort),
            DiscoveryAddress = new IPEndPoint(IPAddress.Any, Properties.DiscoveryPort),
            AdvertisedAddress = string.IsNullOrWhiteSpace(Properties.PublicIp) ? null : Properties.PublicIp.Trim(),
            IdentityKeyPath = Properties.IdentityKeyPath,
            Tls = Properties.Tls,
            TlsCertificatePath = string.IsNullOrWhiteSpace(Properties.TlsCertificatePath) ? null : Properties.TlsCertificatePath.Trim(),
            TlsPrivateKeyPath = string.IsNullOrWhiteSpace(Properties.TlsPrivateKeyPath) ? null : Properties.TlsPrivateKeyPath.Trim(),
            MaximumPeers = Math.Max(1, Properties.MaxPlayers)
        }, identity, ResourcePackManager.Load(Properties.ResourcePacksPath));
        PlayerData = new PlayerDataStore("players");
    }

    public World CreateWorld(
        string identifier,
        Action<World> configure,
        IWorldProvider? provider = null,
        string? providerName = null
    ) {
        if (Started && Properties.Ticking == "world" && !Gameplay.IsWriteLockHeld)
            throw new InvalidOperationException("Create worlds during the exclusive gameplay phase.");
        if (Started && Properties.Ticking == "default" && Environment.CurrentManagedThreadId != coordinatorThread)
            throw new InvalidOperationException("Create worlds on the server thread.");
        string worldDirectory = GetWorldDirectory(identifier);
        ArgumentNullException.ThrowIfNull(configure);
        if (provider is not null && providerName is not null)
            throw new ArgumentException("Specify a provider instance or provider name, not both.");

        foreach (World existing in Worlds) {
            if (string.Equals(existing.Identifier, identifier, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"World '{identifier}' already exists.");
        }

        if (providerName is not null) {
            if (Started && Directory.Exists(worldDirectory))
                throw new InvalidOperationException($"World storage already exists for '{identifier}'.");
            Directory.CreateDirectory(worldDirectory);
            provider = Providers.Create(providerName, worldDirectory);
        }

        World world;
        try {
            world = new(identifier, Generators, generation ??= new ChunkGenerationService(4, 1024), LootTables, provider: provider);
        } catch {
            provider?.Dispose();
            throw;
        }

        world.Server = this;
        try {
            world.Initialize(configure, Events);
        } catch {
            world.Dispose();
            throw;
        }

        worlds.Add(world);
        Volatile.Write(ref worldSnapshot, Array.AsReadOnly(worlds.ToArray()));

        if (Started) {
            if (workers.Length == 0) {
                world.OwnerThread = coordinatorThread;
                world.Started = true;
            } else if (workers.Length < Properties.TickingThreads) {
                WorldTickWorker worker = new(this, workers.Length, [world]);
                world.Started = true;
                worker.Start();
                workers = [.. workers, worker];
            } else {
                WorldTickWorker worker = workers.MinBy(candidate => candidate.WorldCount)!;
                worker.AddWorld(world);
            }
        }

        return world;
    }

    public World LoadWorld(string identifier, Action<World> configure, string? providerName = null) {
        if (Started && Properties.Ticking == "world" && !Gameplay.IsWriteLockHeld)
            throw new InvalidOperationException("Load worlds during the exclusive gameplay phase.");
        if (Started && Properties.Ticking == "default" && Environment.CurrentManagedThreadId != coordinatorThread)
            throw new InvalidOperationException("Load worlds on the server thread.");

        string worldDirectory = GetWorldDirectory(identifier);
        ArgumentNullException.ThrowIfNull(configure);
        foreach (World world in Worlds) {
            if (string.Equals(world.Identifier, identifier, StringComparison.OrdinalIgnoreCase)) return world;
        }
        if (!Directory.Exists(worldDirectory)) throw new DirectoryNotFoundException($"World '{identifier}' was not found.");

        IWorldProvider provider = Providers.Create(providerName ?? Properties.WorldProvider, worldDirectory);
        return CreateWorld(identifier, configure, provider);
    }

    public World GetWorld() => GetWorld(Properties.DefaultWorldName);

    public World GetWorld(string identifier) {
        IReadOnlyList<World> snapshot = Worlds;
        for (int index = 0; index < snapshot.Count; index++) {
            World world = snapshot[index];
            if (string.Equals(world.Identifier, identifier, StringComparison.OrdinalIgnoreCase)) return world;
        }

        throw new KeyNotFoundException($"World '{identifier}' was not found.");
    }

    static string GetWorldDirectory(string identifier) {
        ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
        if (identifier is "." or ".." || identifier.IndexOfAny(['/', '\\']) >= 0 ||
            identifier.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("World name contains invalid file-name characters.", nameof(identifier));

        return Path.GetFullPath(Path.Combine("worlds", identifier));
    }

    public Player? GetPlayer(string username) {
        IReadOnlyList<World> snapshot = Worlds;
        for (int index = 0; index < snapshot.Count; index++) {
            World world = snapshot[index];
            Player? player = world.GetPlayer(username);
            if (player is not null) return player;
        }

        return null;
    }

    public Player? GetPlayerByXuid(string xuid) {
        IReadOnlyList<World> snapshot = Worlds;
        for (int index = 0; index < snapshot.Count; index++) {
            World world = snapshot[index];
            Player? player = world.GetPlayerByXuid(xuid);
            if (player is not null) return player;
        }

        return null;
    }

    public void Broadcast(DataPacket packet, Player? exclude = null) {
        ArgumentNullException.ThrowIfNull(packet);
        foreach (World world in worlds) {
            foreach (Dimension dimension in world.Dimensions.Values) dimension.Broadcast(packet, exclude);
        }
    }

    public void Start() {
        if (Started) throw new InvalidOperationException("The server has already started.");
        if (Properties.Ticking is not ("default" or "world"))
            throw new InvalidOperationException("Ticking must be default or world. Dimension mode is not implemented yet.");
        if (Properties.TickingThreads is < 1 or > 64 || Properties.TickDistance is < 0 or > 32)
            throw new InvalidOperationException("Ticking threads must be 1 to 64 and tick distance must be 0 to 32.");
        if (Worlds.Count == 0) throw new InvalidOperationException("Create a world before starting the server.");

        _ = GetWorld();

        EntityPalette.Freeze();
        BlockPalette.Freeze();
        ItemPalette.Freeze();

        Commands.Prepare();

        CookingPalette.Initialize();

        BlockActors.Freeze();
        Structures.Freeze();
        Features.Freeze();
        FeatureRules.Freeze();

        Network.SerializedPackets.SerializeDefault();

        coordinatorThread = Environment.CurrentManagedThreadId;
        nextAutosaveTick = Properties.AutosaveIntervalSeconds > 0 ? (ulong)Properties.AutosaveIntervalSeconds * 20 : ulong.MaxValue;
        Started = true;
        foreach (World world in worlds) {
            world.Started = true;
            world.OwnerThread = Environment.CurrentManagedThreadId;
        }

        if (Properties.Ticking == "world") {
            int count = Math.Min(Properties.TickingThreads, Worlds.Count);
            workers = new WorldTickWorker[count];
            for (int index = 0; index < count; index++) {
                World[] assigned = worlds.Where((_, worldIndex) => worldIndex % count == index).ToArray();
                workers[index] = new WorldTickWorker(this, index, assigned);
            }

            foreach (WorldTickWorker worker in workers) worker.Start();
            Logger.Scoped("Ticking").Info($"World ticking uses {workers.Length} persistent worker(s).");
        }

        WarmupLoader.Run(this);

        Network.Start();
    }

    public void Stop() {
        Interlocked.Exchange(ref stopping, 1);
    }

    /// <summary>
    /// Queues saves for world chunks, game rules, and online player data.
    /// </summary>
    public bool SaveAll() {
        if (Started && Properties.Ticking == "world" && !Gameplay.IsWriteLockHeld)
            throw new InvalidOperationException("Save worlds during the exclusive gameplay phase.");
        if (Started && Properties.Ticking == "default" && Environment.CurrentManagedThreadId != coordinatorThread)
            throw new InvalidOperationException("Save worlds on the server thread.");

        bool queued = true;
        foreach (World world in Worlds) {
            foreach (Dimension dimension in world.Dimensions.Values) {
                if (!dimension.FlushStorage()) queued = false;
                foreach (Player player in dimension.GetPlayers()) {
                    if (!player.Disposed && !PlayerData.Save(player)) queued = false;
                }
            }

            if (world.Storage is { } storage) {
                if (storage.SupportsWorldData && !world.GameRules.Save()) queued = false;
                if (!storage.Flush(world.Identifier)) queued = false;
            }
        }

        return queued;
    }

    [Warmup]
    public void Tick() {
        if (Started && Environment.CurrentManagedThreadId != coordinatorThread)
            throw new InvalidOperationException("Server.Tick must run on the server thread.");

        long start = Stopwatch.GetTimestamp();
        using TickMetrics.TickScope timing = Ticks.Begin(start);
        using ProfilerZone zone = Profiler.Zone("Server.Tick");
        TickValue++;

        if (Properties.AutosaveIntervalSeconds > 0 && TickValue >= nextAutosaveTick && autosaveWorlds.Count == 0) {
            using TickMetrics.PhaseScope autosaveTiming = TickMetrics.Measure(TickPhase.AutosaveCoordination);
            nextAutosaveTick = TickValue + (ulong)Properties.AutosaveIntervalSeconds * 20;
            autosaveStarted = Stopwatch.GetTimestamp();
            autosaveWorlds = Worlds;
            autosaveRequest++;
            Logger.Scoped("Storage").Info("Starting autosave.");
            foreach (World world in autosaveWorlds) Volatile.Write(ref world.AutosaveRequested, autosaveRequest);
        }

        if (workers.Length == 0) {
            if (Commands.HasQueuedCommands) {
                using (TickMetrics.Measure(TickPhase.Commands)) Commands.Tick();
            }
            IReadOnlyList<World> snapshot = Worlds;
            for (int index = 0; index < snapshot.Count; index++) snapshot[index].Tick();
        } else {
            using (TickMetrics.Measure(TickPhase.Commands)) Poll();
        }

        if (autosaveWorlds.Count > 0) {
            using TickMetrics.PhaseScope autosaveTiming = TickMetrics.Measure(TickPhase.AutosaveCoordination);
            bool completed = true;
            long finished = autosaveStarted;
            foreach (World world in autosaveWorlds) {
                if (Volatile.Read(ref world.AutosaveCompleted) != autosaveRequest) {
                    completed = false;
                    break;
                }
                finished = Math.Max(finished, world.AutosaveFinished);
            }
            if (completed) {
                double milliseconds = (finished - autosaveStarted) * 1000.0 / Stopwatch.Frequency;
                Logger.Scoped("Storage").Info(FormattableString.Invariant($"Autosave completed in {milliseconds:F3} ms."));
                autosaveWorlds = [];
            }
        }

        using (TickMetrics.Measure(TickPhase.ProfilerFrameMark)) Profiler.FrameMark();
        Ticks.Record(start);
    }

    public void Poll() {
        if (Started && Environment.CurrentManagedThreadId != coordinatorThread)
            throw new InvalidOperationException("Server.Poll must run on the server thread.");
        if (workers.Length == 0) return;
        Commands.Tick();
    }

    public void Dispose() {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;

        foreach (WorldTickWorker worker in workers) worker.Stop();
        foreach (WorldTickWorker worker in workers) worker.Dispose();

        Gameplay.EnterWriteLock();
        try {
            try {
                Events.Emit(new ServerStoppingEvent());
            } finally {
                Network.Dispose();
                PlayerData.Dispose();
                generation?.Dispose();
                foreach (World world in worlds) world.Dispose();
            }
        } finally {
            Gameplay.ExitWriteLock();
            Events.Clear();
            Gameplay.Dispose();
        }
    }
}
