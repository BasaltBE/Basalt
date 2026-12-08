using System.Buffers.Binary;
using System.Text;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Basalt.Network;
using BasaltBE.Basalt.Network.Handlers;
using BasaltBE.Basalt.UI.Forms;
using BasaltBE.Basalt.UI.Scoreboards;
using BasaltBE.Basalt.Warmup;
using BasaltBE.Basalt.Worlds;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Network.Types;
using BasaltBE.Nbt.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Entities;

[Warmup]
public sealed class Player : Entity, IDisposable {
    public readonly Lock Sync = new();
    internal readonly Lock TickSync = new();
    internal readonly NetworkManager Network;
    public readonly PlayerAbilities Abilities = new();
    public readonly PlayerPermissions Permissions;

    public World World;
    public Dimension Dimension;

    /// <summary>
    /// NetherNet connection associated with this player.
    /// </summary>
    public readonly NetworkPeer Peer;

    /// <summary>Username from the Bedrock login data.</summary>
    public readonly string Username;

    /// <summary>Xbox user ID from the Bedrock login data.</summary>
    public readonly string Xuid;

    /// <summary>Player UUID from the Bedrock login data.</summary>
    public readonly Guid Uuid;

    /// <summary>Device operating system identifier from the Bedrock login data.</summary>
    public readonly int DeviceOS;

    /// <summary>Device name from the Bedrock login data.</summary>
    public readonly string DeviceName;

    /// <summary>Serialized skin data from the Bedrock login data.</summary>
    public readonly byte[] Skin;
    internal InputMode InputMode;
    internal readonly PlayerListEntry ListEntry;
    internal readonly long RosterEntrySize;
    internal bool Listed;

    public int ChunkRadius = 16;
    public bool Spawned;
    public GameType GameType = GameType.Survival;
    internal BlockPos? BreakingBlock;
    internal BlockPermutation? BlockBreakPermutation;
    internal ulong BlockBreakTick;
    internal uint BlockBreakDurationTicks;
    internal double BlockBreakProgress;
    internal bool BlockBreakCracking;
    internal Container? OpenedContainer;
    internal ulong VirtualContainerSessionId;
    internal ulong ClosingVirtualContainerSessionId;
    internal int PendingCommands;

    /// <summary>A list of resource packs requested by the player. </summary>
    internal readonly HashSet<Guid> RequestedResourcePacks = [];

    public bool Disposed;
    internal bool NetworkConnected;
    internal NetworkManager.OutgoingPacketQueue? OutgoingPackets;
    internal bool TransferPendingInput;
    internal PlayerChunkRenderingTrait? ChunkRendering;
    readonly FormManager forms;
    private Scoreboard?[]? scoreboards;

    public void SendPacket(DataPacket packet, bool reliable = true, bool immediate = false) =>
        Network.SendPacket(this, packet, reliable, immediate);

    public void SendPacket(ReadOnlySpan<DataPacket> packets, bool reliable = true, bool immediate = false) =>
        Network.SendPacket(this, packets, reliable, immediate);

    public bool QueueCommand(string command) => Network.Server.Commands.Enqueue(this, command, new CommandOriginData {
        Uuid = ListEntry.AddEntry!.Uuid,
        PlayerId = UniqueId
    });

    public uint ShowForm(Form form) => forms.Show(form);

    public uint ShowForm(DataDrivenForm form) => forms.Show(form);

    internal void HandleDataStoreUpdate(DataStoreUpdate update) => forms.Handle(update);

    public Scoreboard? GetScoreboard(ScoreboardType type) {
        World.CheckOwnership();
        if (!Enum.IsDefined(type)) throw new ArgumentOutOfRangeException(nameof(type));

        return scoreboards?[(int)type];
    }

    public void SetScoreboard(Scoreboard board) {
        ArgumentNullException.ThrowIfNull(board);
        World.CheckOwnership();
        ObjectDisposedException.ThrowIf(Disposed, this);
        if (board.Player != this) throw new ArgumentException("Scoreboard belongs to another player.", nameof(board));

        int slot = (int)board.Type;
        scoreboards ??= new Scoreboard?[3];
        if (scoreboards[slot] == board) return;

        scoreboards[slot]?.Detach();
        scoreboards[slot] = board;
        if (Spawned) board.Update();
    }

    public bool RemoveScoreboard(ScoreboardType type) {
        Scoreboard? board = GetScoreboard(type);
        if (board is null) return false;

        board.Detach();
        scoreboards![(int)type] = null;
        return true;
    }

    public override void Tick() {
        if (Movement is { } movement) movement.PlayerCombatMotion = default;
        base.Tick();
        if (!Spawned || Disposed) return;

        if (BreakingBlock is not null) PlayerAuthInputHandler.AdvanceBlockBreak(this);
        if (scoreboards is not null)
            foreach (Scoreboard? board in scoreboards) board?.Update();
    }

    internal void HandleFormResponse(ModalFormResponsePacket packet) => forms.Handle(packet);

    public Player(
        NetworkManager network,
        World world,
        Dimension dimension,
        NetworkPeer peer,
        string username,
        string xuid,
        Guid uuid,
        int deviceOS,
        string deviceName,
        byte[] skin
    ) : base(EntityPalette.Find("minecraft:player"), 1.62f) {
        Network = network;
        forms = new FormManager(this);
        World = world;
        Dimension = dimension;
        Peer = peer;
        Username = username;
        Xuid = xuid;
        Permissions = network.Server.Permissions.Get(xuid, username);
        Uuid = uuid;
        DeviceOS = deviceOS;
        DeviceName = deviceName;
        Skin = skin;
        RosterEntrySize = skin.Length + (long)Encoding.UTF8.GetByteCount(username) + Encoding.UTF8.GetByteCount(xuid) + 64;
        Span<byte> uuidBytes = stackalloc byte[16];
        uuid.TryWriteBytes(uuidBytes, bigEndian: true, out _);
        ListEntry = new PlayerListEntry {
            Action = PlayerListAction.Add,
            AddEntry = new PlayerListAddEntry {
                Uuid = new Uuid {
                    MostSignificantBits = BinaryPrimitives.ReadUInt64BigEndian(uuidBytes),
                    LeastSignificantBits = BinaryPrimitives.ReadUInt64BigEndian(uuidBytes[8..])
                },
                ActorId = UniqueId,
                Name = username,
                Xuid = xuid,
                BuildPlatform = (BuildPlatform)deviceOS,
                SkinBytes = skin
            }
        };
        Position.X = dimension.SpawnPosition.X;
        Position.Y = dimension.SpawnPosition.Y;
        Position.Z = dimension.SpawnPosition.Z;

        Attributes.Set("minecraft:movement", 0, float.MaxValue, 0.1f, 0, float.MaxValue, 0.1f);
        Attributes.Set("minecraft:underwater_movement", 0, float.MaxValue, 0.02f, 0, float.MaxValue, 0.02f);
        Attributes.Set("minecraft:lava_movement", 0, float.MaxValue, 0.02f, 0, float.MaxValue, 0.02f);

        SetFlag(ActorFlag.HasGravity, true);
        SetFlag(ActorFlag.Breathing, true);
        SetFlag(ActorFlag.CanShowName, true);
        SetFlag(ActorFlag.AlwaysShowName, true);
        SetFlag(ActorFlag.CanClimb, true);
        SetFlag(ActorFlag.CanSwim, true);
    }

    public bool SetGameType(GameType gameType) {
        if (gameType is not (GameType.Survival or GameType.Creative or GameType.Adventure or GameType.Spectator))
            throw new ArgumentOutOfRangeException(nameof(gameType));
        if (GameType == gameType) return false;

        GameType = gameType;
        bool canBuild = gameType is GameType.Survival or GameType.Creative;
        bool spectator = gameType == GameType.Spectator;
        Abilities.Set(PlayerAbility.Build, canBuild);
        Abilities.Set(PlayerAbility.Mine, canBuild);
        Abilities.Set(PlayerAbility.MayFly, gameType is GameType.Creative or GameType.Spectator);
        Abilities.Set(PlayerAbility.InstantBuild, gameType == GameType.Creative);
        Abilities.Set(PlayerAbility.Invulnerable, gameType is GameType.Creative or GameType.Spectator);
        Abilities.Set(PlayerAbility.Flying, spectator);
        Abilities.Set(PlayerAbility.NoClip, spectator);

        if (Spawned) {
            SendPacket(new SetPlayerGameTypePacket { GameType = gameType });
            SendPacket(Abilities.CreateUpdate(UniqueId, Permissions));
            Dimension.Broadcast(new UpdatePlayerGameTypePacket {
                GameType = gameType,
                TargetPlayerUniqueId = UniqueId,
                Tick = Movement?.InputTick ?? 0
            }, this);
        }

        return true;
    }

    internal void LoadData(CompoundTag data, bool restoredLocation) {
        Read(data);
        if (data.Get<IntTag>("GameType") is { } gameType && Enum.IsDefined((GameType)gameType.Value))
            SetGameType((GameType)gameType.Value);
        if (!restoredLocation) return;

        Position.X = data.Get<FloatTag>("PosX")?.Value ?? Position.X;
        Position.Y = data.Get<FloatTag>("PosY")?.Value ?? Position.Y;
        Position.Z = data.Get<FloatTag>("PosZ")?.Value ?? Position.Z;
        Rotation.X = data.Get<FloatTag>("RotationX")?.Value ?? Rotation.X;
        Rotation.Y = data.Get<FloatTag>("RotationY")?.Value ?? Rotation.Y;
        HeadRotation = data.Get<FloatTag>("HeadRotation")?.Value ?? HeadRotation;
        if (!float.IsFinite(Position.X) || !float.IsFinite(Position.Y) || !float.IsFinite(Position.Z) ||
            !float.IsFinite(Rotation.X) || !float.IsFinite(Rotation.Y) || !float.IsFinite(HeadRotation)) {
            Position.X = Dimension.SpawnPosition.X;
            Position.Y = Dimension.SpawnPosition.Y;
            Position.Z = Dimension.SpawnPosition.Z;
            Rotation.X = 0;
            Rotation.Y = 0;
            HeadRotation = 0;
        }
    }

    internal CompoundTag SaveData() {
        CompoundTag data = new() { Name = "Player" };
        data.Add("World", new StringTag { Value = World.Identifier });
        data.Add("Dimension", new StringTag { Value = Dimension.Identifier });
        data.Add("PosX", new FloatTag { Value = Position.X });
        data.Add("PosY", new FloatTag { Value = Position.Y });
        data.Add("PosZ", new FloatTag { Value = Position.Z });
        data.Add("RotationX", new FloatTag { Value = Rotation.X });
        data.Add("RotationY", new FloatTag { Value = Rotation.Y });
        data.Add("HeadRotation", new FloatTag { Value = HeadRotation });
        data.Add("GameType", new IntTag { Value = (int)GameType });
        Write(data);

        return data;
    }

    public void Teleport(Vec3 position) {
        ArgumentNullException.ThrowIfNull(position);
        using Lock.Scope tickSync = TickSync.EnterScope();
        World.CheckOwnership();
        if (Disposed || !Spawned) throw new InvalidOperationException("Only a spawned player can teleport.");
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z) ||
            MathF.Abs(position.X) > 30_000_000 || MathF.Abs(position.Y) > 30_000_000 || MathF.Abs(position.Z) > 30_000_000)
            throw new ArgumentOutOfRangeException(nameof(position));

        OpenedContainer?.Close(this);
        Position.X = position.X;
        Position.Y = position.Y;
        Position.Z = position.Z;

        if (Movement is { } movement) {
            movement.Motion.X = 0;
            movement.Motion.Y = 0;
            movement.Motion.Z = 0;
            movement.Jumping = false;
            movement.HorizontalCollision = false;
            movement.VerticalCollision = false;
            movement.Grounded = false;
        }
        GetTrait<EntityHealthTrait>()?.ResetFallDamage();
        OnMove();

        MovePlayerPacket update = new() {
            PlayerRuntimeId = RuntimeId,
            Position = GetHeadPosition(),
            Rotation = Rotation,
            HeadRotation = HeadRotation,
            PositionMode = 1,
            Tick = Movement?.InputTick ?? 0
        };
        SendPacket(update);
        Dimension.Broadcast(update, this, exclude: this);
    }

    public void TransferTo(Dimension dimension) => TransferTo(dimension, null);

    public void TransferTo(Dimension dimension, Vec3? position) {
        ArgumentNullException.ThrowIfNull(dimension);
        using Lock.Scope tickSync = TickSync.EnterScope();
        if (Disposed || !Spawned) throw new InvalidOperationException("Only a spawned player can transfer dimensions.");

        World sourceWorld = World;
        Dimension sourceDimension = Dimension;
        World targetWorld = dimension.World
            ?? throw new InvalidOperationException("The target dimension does not belong to a world.");
        if (!ReferenceEquals(targetWorld.Server, Network.Server))
            throw new ArgumentException("The target dimension belongs to another server.", nameof(dimension));
        if (dimension.Type == DimensionType.Undefined && dimension.CustomDefinition is null)
            throw new ArgumentException("The target dimension has no supported Bedrock dimension type.", nameof(dimension));
        if (position is not null && (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z) ||
            MathF.Abs(position.X) > 30_000_000 || MathF.Abs(position.Y) > 30_000_000 || MathF.Abs(position.Z) > 30_000_000))
            throw new ArgumentOutOfRangeException(nameof(position));
        if (ReferenceEquals(sourceDimension, dimension)) {
            if (position is not null) Teleport(position);
            return;
        }

        sourceWorld.CheckOwnership();
        targetWorld.CheckOwnership();
        if (!ReferenceEquals(targetWorld, sourceWorld) &&
            (targetWorld.GetPlayerByXuid(Xuid) is not null || targetWorld.GetPlayer(Username) is not null))
            throw new InvalidOperationException("The target world already contains this player's identity.");

        OpenedContainer?.Close(this);
        PlayerAuthInputHandler.StopBlockBreak(this);
        ChunkRendering?.UnloadChunks();
        OnDespawn();
        sourceWorld.RemovePlayer(this);

        World = targetWorld;
        Dimension = dimension;
        Position.X = position?.X ?? dimension.SpawnPosition.X;
        Position.Y = position?.Y ?? dimension.SpawnPosition.Y;
        Position.Z = position?.Z ?? dimension.SpawnPosition.Z;
        Rotation.X = 0;
        Rotation.Y = 0;
        HeadRotation = 0;
        SetFlag(ActorFlag.Moving, false);
        SetFlag(ActorFlag.Sneaking, false);
        SetFlag(ActorFlag.Sprinting, false);
        SetFlag(ActorFlag.Swimming, false);
        SetFlag(ActorFlag.Gliding, false);
        SetFlag(ActorFlag.Crawling, false);

        if (Movement is { } movement) {
            movement.Motion.X = 0;
            movement.Motion.Y = 0;
            movement.Motion.Z = 0;
            movement.Jumping = false;
            movement.HorizontalCollision = false;
            movement.VerticalCollision = false;
            movement.Grounded = false;
        }

        targetWorld.AddPlayer(this);
        OnSpawn();
        GetTrait<EntityHealthTrait>()?.GrantFallDamageGrace();
        OnMove();
        TransferPendingInput = true;

        if (sourceDimension.RuntimeId != dimension.RuntimeId) {
            SendPacket(new ChangeDimensionPacket
            {
                DimensionId = dimension.RuntimeId,
                Position = GetHeadPosition(),
                Respawn = true,
                LoadingScreenId = 0
            });
        }

        ulong inputTick = Movement?.InputTick ?? 0;
        SendPacket(new MovePlayerPacket {
            PlayerRuntimeId = RuntimeId,
            Position = GetHeadPosition(),
            Rotation = Rotation,
            HeadRotation = HeadRotation,
            PositionMode = 1,
            OnGround = false,
            RidingRuntimeId = 0,
            Tick = inputTick
        });
        SendPacket(Attributes.CreateUpdate(RuntimeId, all: true, tick: inputTick)!);
        SendPacket(Flags.CreateUpdate(RuntimeId, inputTick));
        SendPacket(Abilities.CreateUpdate(UniqueId, Permissions));
        Dimension.SendWeather(this);
    }

    public void Dispose() {
        lock (Sync) {
            if (Disposed) return;
            Disposed = true;
            Volatile.Write(ref NetworkConnected, false);
            OutgoingPackets?.Dispose();
            OutgoingPackets = null;
            forms.Clear();
        }
    }
}
