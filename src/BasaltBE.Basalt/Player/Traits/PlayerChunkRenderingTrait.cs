using BasaltBE.Basalt.Profiling;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Basalt.Binary;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Network;
using BasaltBE.Basalt.Worlds.Dimensions.Chunks;
using BasaltBE.Basalt.Worlds.Types;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Types;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Basalt.Entities.Traits;

[EntityTraitAppliesTo(Identifiers = ["minecraft:player"])]
public sealed class PlayerChunkRenderingTrait : EntityTrait {
    const int ChunksPerTick = 64;
    const int ChunkSendsPerTick = 16;
    const int ChunkRequestBudgetMilliseconds = 2;
    const int PendingChecksPerTick = ChunksPerTick * 4;
    const int MovementPacketsPerBatch = 2048;
    const ulong MaximumOutgoingBufferedBytes = 16 * 1024;
    const int ChunkDataCapacity = 64 * 1024;
    const int MaximumChunkDataCapacity = 4 * 1024 * 1024 - 128;
    const float TntMotionStopSquared = 0.0001f;
    const float PlayerPositionThresholdSquared = 0.01f * 0.01f;
    const float PlayerRotationThreshold = 1;
    [ThreadStatic]
    static ChunkSendResources? chunkSendResources;

    readonly Player player;
    readonly HashSet<long> loadedChunks = new(ChunkKeyComparer.Instance);
    readonly HashSet<long> requestedChunks = new(ChunkKeyComparer.Instance);
    readonly List<long> pendingChunks = [];
    readonly List<long> deferredChunks = [];
    readonly List<long> removedChunks = [];
    readonly Dictionary<ulong, EntityRenderState> renderedEntities = [];
    readonly ConcurrentDictionary<ulong, byte> visibleEntityIds = new(1, 0);
    readonly List<ulong> removedEntities = [];
    readonly List<Entity> nearbyEntities = [];
    readonly List<DataPacket> movementPackets = new(MovementPacketsPerBatch);
    readonly Stack<MoveActorDeltaPacket> movementPacketPool = [];
    readonly Stack<MoveActorAbsolutePacket> playerMovementPacketPool = [];
    readonly Stack<SetActorMotionPacket> motionPacketPool = [];
    readonly Action<DataPacket> sendEntityPacket;
    ulong renderPass;
    readonly BlockPos publisherPosition = new();
    readonly NetworkChunkPublisherUpdatePacket publisherPacket = new();

    int spawnReady;
    int chunkX = int.MinValue;
    int chunkZ = int.MinValue;
    int viewDistance = -1;
    int ringRadius;
    int ringIndex;
    int pendingHead;
    int deferredHead;
    int publisherChunkX = int.MinValue;
    int publisherChunkZ = int.MinValue;
    int publisherViewDistance = -1;
    bool started;
    ulong chunkSendBlockedTick;
    ulong chunkSendTick;
    int chunksSentThisTick;

    public PlayerChunkRenderingTrait(Entity entity) : base(entity) {
        player = entity as Player ?? throw new ArgumentException("Player chunk rendering requires a Player entity.", nameof(entity));
        sendEntityPacket = packet => player.SendPacket(packet);
    }

    public override void OnSpawn() => Volatile.Write(ref spawnReady, 1);

    public bool Viewing(int chunkX, int chunkZ) => loadedChunks.Contains(HashChunk(chunkX, chunkZ));

    public bool Viewing(Entity entity) => visibleEntityIds.ContainsKey(entity.RuntimeId);

    internal void RemoveEntity(Entity entity) {
        if (!renderedEntities.Remove(entity.RuntimeId)) return;
        visibleEntityIds.TryRemove(entity.RuntimeId, out _);
        sendEntityPacket(new RemoveActorPacket { ActorId = entity.UniqueId });
    }

    public override void OnRemove() => OnDespawn();

    internal void UnloadChunks() {
        foreach (long hash in loadedChunks) {
            GetPosition(hash, out int x, out int z);
            SendUnload(x, z);
        }
    }

    public override void OnDespawn() {
        Volatile.Write(ref spawnReady, 0);
        started = false;
        if (loadedChunks.Count > 0) {
            player.Dimension.RemoveChunkViewers(player, loadedChunks);
            loadedChunks.Clear();
        }
        requestedChunks.Clear();
        pendingChunks.Clear();
        deferredChunks.Clear();
        removedChunks.Clear();
        renderedEntities.Clear();
        visibleEntityIds.Clear();
        removedEntities.Clear();
        nearbyEntities.Clear();
        pendingHead = 0;
        deferredHead = 0;
        ringRadius = 0;
        ringIndex = 0;
        chunkX = int.MinValue;
        chunkZ = int.MinValue;
        viewDistance = -1;
        publisherChunkX = int.MinValue;
        publisherChunkZ = int.MinValue;
        publisherViewDistance = -1;
        chunkSendBlockedTick = 0;
        chunkSendTick = 0;
        chunksSentThisTick = 0;
    }

    public override void Tick() {
        if (Volatile.Read(ref spawnReady) == 0 || player.Disposed) return;

        using ProfilerZone profile = Profiler.Zone("PlayerRendering.Tick");

        int nextChunkX = (int)MathF.Floor(player.Position.X) >> 4;
        int nextChunkZ = (int)MathF.Floor(player.Position.Z) >> 4;
        int nextViewDistance = Math.Clamp(
            player.ChunkRadius,
            0,
            Math.Min(player.Network.Server.Properties.MaxViewDistance, ChunkViewMath.MaxBedrockViewDistance)
        );

        if (!started || chunkX != nextChunkX || chunkZ != nextChunkZ || viewDistance != nextViewDistance) {
            chunkX = nextChunkX;
            chunkZ = nextChunkZ;
            viewDistance = nextViewDistance;
            ResetRing();
            if (started) {
                RemoveOutOfRangeChunks();
                SendPublisherUpdate();
            }
            started = true;
        }

        if (deferredHead < deferredChunks.Count || ringRadius <= viewDistance) {
            long requestDeadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * ChunkRequestBudgetMilliseconds / 1000;
            RetryDeferredChunks(requestDeadline);
            RequestChunks(requestDeadline);
        }

        ReadOnlySpan<Entity> entities;
        if (loadedChunks.Count == 0) {
            entities = [];
        } else if (player.Dimension.EntityCount > loadedChunks.Count * 2) {
            player.Dimension.EntityIndex.Collect(loadedChunks, nearbyEntities);
            entities = CollectionsMarshal.AsSpan(nearbyEntities);
        } else {
            entities = player.Dimension.GetEntities();
        }
        UpdateEntities(entities, sendEntityPacket);
    }

    internal void UpdateEntities(ReadOnlySpan<Entity> entities, Action<DataPacket> send) {
        if ((entities.IsEmpty || loadedChunks.Count == 0) && renderedEntities.Count == 0 && movementPackets.Count == 0) return;

        using ProfilerZone profile = Profiler.Zone("PlayerRendering.UpdateEntities");
        renderPass++;
        int seenCount = 0;
        bool anyRider = false;
        long lastChunkHash = 0;
        bool hasLastChunk = false;
        bool lastChunkViewing = false;
        if (loadedChunks.Count == 0) entities = [];
        foreach (Entity entity in entities) {
            Vec3 entityPosition = entity.Position;
            if (ReferenceEquals(entity, player) || entity.Type is null ||
                entity is Player otherPlayer && (!otherPlayer.Spawned || otherPlayer.Disposed || otherPlayer.Dead || !otherPlayer.Listed) ||
                !float.IsFinite(entityPosition.X) || !float.IsFinite(entityPosition.Y) || !float.IsFinite(entityPosition.Z))
                continue;

            long entityChunk = HashChunk((int)MathF.Floor(entityPosition.X) >> 4, (int)MathF.Floor(entityPosition.Z) >> 4);
            if (!hasLastChunk || entityChunk != lastChunkHash) {
                lastChunkHash = entityChunk;
                hasLastChunk = true;
                lastChunkViewing = loadedChunks.Contains(entityChunk);
            }
            if (!lastChunkViewing) continue;

            if (!renderedEntities.TryGetValue(entity.RuntimeId, out EntityRenderState? state)) {
                if (entity is Player other) {
                    PlayerInventoryTrait? inventory = other.GetTrait<PlayerInventoryTrait>();
                    SerializedAbilitiesData abilities = other.Abilities.CreateData(other.UniqueId, other.Permissions);
                    ActorDataItem[] flags = other.Flags.CreateSnapshot();
                    send(new AddPlayerPacket {
                        Uuid = other.ListEntry.AddEntry!.Uuid,
                        Name = other.Username,
                        RuntimeId = other.RuntimeId,
                        Position = other.Position,
                        Velocity = other.Movement?.Motion ?? new Vec3(),
                        Rotation = other.Rotation,
                        HeadRotation = other.HeadRotation,
                        GameType = other.GameType,
                        CarriedItem = inventory?.Inventory.GetItem(inventory.SelectedSlot)?.ToNetworkStackDescriptor() ?? new(),
                        ActorData = flags,
                        Abilities = abilities,
                        BuildPlatform = (BuildPlatform)other.DeviceOS
                    });
                    if (inventory?.Offhand.GetItem(0) is not null) send(inventory.CreateOffhandEquipment());
                    if (other.GetTrait<EntityArmorTrait>() is { } armor) send(armor.CreateEquipmentPacket());
                    send(new UpdateAbilitiesPacket { Data = abilities });
                    send(new SetActorDataPacket {
                        ActorRuntimeId = other.RuntimeId,
                        ActorData = flags,
                        Tick = other.Movement?.InputTick ?? 0
                    });
                } else if (entity.GetTrait<PlayerAppearanceTrait>() is { SkinBytes.Length: > 0 } appearance) {
                    string name = entity.Flags.NameTag ?? "NPC";
                    send(new PlayerListPacket {
                        Entries = [new PlayerListEntry {
                            Action = PlayerListAction.Add,
                            AddEntry = new PlayerListAddEntry {
                                Uuid = appearance.ProfileId,
                                ActorId = entity.UniqueId,
                                Name = name,
                                BuildPlatform = BuildPlatform.Win32,
                                SkinBytes = appearance.SkinBytes
                            }
                        }]
                    });
                    send(new AddPlayerPacket {
                        Uuid = appearance.ProfileId,
                        Name = name,
                        RuntimeId = entity.RuntimeId,
                        Position = entity.Position,
                        Rotation = entity.Rotation,
                        HeadRotation = entity.HeadRotation,
                        BuildPlatform = BuildPlatform.Win32,
                        ActorData = entity.Flags.CreateSnapshot(),
                        Abilities = new SerializedAbilitiesData { TargetPlayerRawId = entity.UniqueId }
                    });
                    send(new PlayerListPacket {
                        Entries = [new PlayerListEntry {
                            Action = PlayerListAction.Remove,
                            RemoveEntry = new PlayerListRemoveEntry { Uuid = appearance.ProfileId }
                        }]
                    });
                } else if (entity is ItemEntity item) {
                    send(new AddItemActorPacket {
                        ActorId = item.UniqueId,
                        RuntimeId = item.RuntimeId,
                        Item = item.Item.ToNetworkStackDescriptor(),
                        Position = item.Position,
                        Velocity = item.Movement?.Motion ?? new Vec3(),
                        ActorData = item.Flags.CreateSnapshot(),
                        IsFromFishing = item.FromFishing
                    });
                } else {
                    PrimedTntTrait? primedTnt = entity.GetTrait<PrimedTntTrait>();
                    ProjectileTrait? projectile = entity.GetTrait<ProjectileTrait>();
                    Vec3? spawnPosition = projectile?.SpawnTick == player.Dimension.TickValue
                        ? projectile.SpawnPosition
                        : null;
                    Vec3 position = spawnPosition ?? entity.Position;
                    if (primedTnt is not null)
                        position = new Vec3 { X = entity.Position.X, Y = entity.Position.Y + 0.5f, Z = entity.Position.Z };

                    send(new AddActorPacket {
                        ActorId = entity.UniqueId,
                        RuntimeId = entity.RuntimeId,
                        ActorType = entity.Type.Identifier,
                        Position = position,
                        Velocity = entity.Movement?.Motion ?? new Vec3(),
                        Rotation = entity.Rotation,
                        HeadRotation = entity.HeadRotation,
                        BodyRotation = entity.Rotation.Y,
                        Attributes = entity.Attributes.CreateSnapshot(),
                        ActorData = primedTnt is not null
                            ? [.. entity.Flags.CreateSnapshot(), primedTnt.CreateFuseTime()]
                            : entity switch {
                                FallingBlockEntity fallingBlock => [.. entity.Flags.CreateSnapshot(), fallingBlock.CreateBlockVariant()],
                                _ when entity.GetTrait<ExperienceOrbTrait>() is { } experienceOrb =>
                                    [.. entity.Flags.CreateSnapshot(), experienceOrb.CreateExperienceValue()],
                                _ when entity.GetTrait<FishingHookTrait>() is { } fishingHook =>
                                    [.. entity.Flags.CreateSnapshot(), fishingHook.CreateOwnerData()],
                                _ when entity.Riding is { } riding =>
                                    [.. entity.Flags.CreateSnapshot(), riding.CreateSeatPositionData()],
                                _ => entity.Flags.CreateSnapshot()
                            },
                        Links = []
                    });
                    if (projectile is not null && entity.Movement is { } projectileMovement) {
                        if (spawnPosition is { } initialPosition) {
                            MoveActorDeltaPacket firstMove = new();
                            firstMove.MoveData.ActorRuntimeId = entity.RuntimeId;
                            firstMove.MoveData.PositionX = initialPosition.X != entity.Position.X ? entity.Position.X : null;
                            firstMove.MoveData.PositionY = initialPosition.Y != entity.Position.Y ? entity.Position.Y : null;
                            firstMove.MoveData.PositionZ = initialPosition.Z != entity.Position.Z ? entity.Position.Z : null;
                            firstMove.MoveData.IsOnGround = false;
                            firstMove.MoveData.Ticks = 0;
                            send(firstMove);
                        }

                        send(new SetActorMotionPacket {
                            TargetRuntimeId = entity.RuntimeId,
                            Motion = projectileMovement.Motion
                        });
                    }
                }
                entity.GetTrait<EntityEffectTrait>()?.SendActive(send);
                state = new EntityRenderState(entity);
                renderedEntities.Add(entity.RuntimeId, state);
                visibleEntityIds.TryAdd(entity.RuntimeId, 0);
            } else if (entity is Player) {
                bool grounded = entity.Movement?.Grounded ?? false;
                float dx = entityPosition.X - state.X;
                float dy = entityPosition.Y - state.Y;
                float dz = entityPosition.Z - state.Z;
                bool moved = dx * dx + dy * dy + dz * dz >= PlayerPositionThresholdSquared;
                bool rotated = MathF.Abs(entity.Rotation.X - state.Pitch) >= PlayerRotationThreshold ||
                    MathF.Abs(MathF.IEEERemainder(entity.Rotation.Y - state.Yaw, 360)) >= PlayerRotationThreshold ||
                    MathF.Abs(MathF.IEEERemainder(entity.HeadRotation - state.HeadYaw, 360)) >= PlayerRotationThreshold;

                if (moved || rotated || grounded != state.Grounded) {
                    MoveActorAbsolutePacket movementPacket = playerMovementPacketPool.TryPop(out MoveActorAbsolutePacket? pooledMovement)
                        ? pooledMovement
                        : new();

                    MoveActorAbsoluteData data = movementPacket.MoveData;
                    data.ActorRuntimeId = entity.RuntimeId;
                    data.Header = grounded ? (byte)0x01 : (byte)0x00;
                    data.Position.X = entityPosition.X;
                    data.Position.Y = entityPosition.Y + entity.HeadOffset;
                    data.Position.Z = entityPosition.Z;
                    data.RotationX = unchecked((byte)(int)(entity.Rotation.X * (256f / 360f)));
                    data.RotationY = unchecked((byte)(int)(entity.Rotation.Y * (256f / 360f)));
                    data.RotationYHead = unchecked((byte)(int)(entity.HeadRotation * (256f / 360f)));
                    movementPackets.Add(movementPacket);
                    state.X = entityPosition.X;
                    state.Y = entityPosition.Y;
                    state.Z = entityPosition.Z;
                    state.Pitch = entity.Rotation.X;
                    state.Yaw = entity.Rotation.Y;
                    state.HeadYaw = entity.HeadRotation;
                    state.Grounded = grounded;
                }
            } else {
                bool isTnt = state.IsTnt;
                int movementUpdateInterval = Math.Max(entity.MovementUpdateInterval, 1);
                if (state.TicksSinceMovementUpdate < movementUpdateInterval) state.TicksSinceMovementUpdate++;

                bool elapsed = state.TicksSinceMovementUpdate >= movementUpdateInterval;
                EntityMovementTrait? movement = elapsed || isTnt ? entity.Movement : null;
                bool grounded = movement?.Grounded ?? false;
                bool movementUpdate = elapsed && (isTnt || state.Grounded != grounded);
                if (elapsed && !movementUpdate) {
                    float dx = entityPosition.X - state.X;
                    float dy = entityPosition.Y - state.Y;
                    float dz = entityPosition.Z - state.Z;
                    float pitch = entity.Rotation.X - state.Pitch;
                    float yaw = entity.Rotation.Y - state.Yaw;
                    float headYaw = entity.HeadRotation - state.HeadYaw;
                    movementUpdate = dx * dx + dy * dy + dz * dz > 0 ||
                        pitch * pitch + yaw * yaw + headYaw * headYaw > 0;
                }

                if (movementUpdate) {
                    MoveActorDeltaPacket movementPacket = movementPacketPool.TryPop(out MoveActorDeltaPacket? pooledMovement)
                        ? pooledMovement
                        : new();
                    movementPacket.MoveData.ActorRuntimeId = entity.RuntimeId;
                    movementPacket.MoveData.PositionX = isTnt || state.X != entityPosition.X ? entityPosition.X : null;
                    movementPacket.MoveData.PositionY = isTnt || state.Y != entityPosition.Y
                        ? entityPosition.Y + (isTnt ? 0.5f : 0)
                        : null;
                    movementPacket.MoveData.PositionZ = isTnt || state.Z != entityPosition.Z ? entityPosition.Z : null;
                    movementPacket.MoveData.RotationX = state.Pitch != entity.Rotation.X
                        ? unchecked((sbyte)(entity.Rotation.X * 256 / 360))
                        : null;
                    movementPacket.MoveData.RotationY = state.Yaw != entity.Rotation.Y
                        ? unchecked((sbyte)(entity.Rotation.Y * 256 / 360))
                        : null;
                    movementPacket.MoveData.RotationYHead = state.HeadYaw != entity.HeadRotation
                        ? unchecked((sbyte)(entity.HeadRotation * 256 / 360))
                        : null;
                    movementPacket.MoveData.IsOnGround = grounded;
                    movementPacket.MoveData.ForceMove = false;
                    movementPacket.MoveData.ForceMoveLocalEntity = false;
                    movementPacket.MoveData.ForceCompletion = false;
                    movementPacket.MoveData.Ticks = (ulong)movementUpdateInterval;
                    movementPackets.Add(movementPacket);
                    state.X = entityPosition.X;
                    state.Y = entityPosition.Y;
                    state.Z = entityPosition.Z;
                    state.Pitch = entity.Rotation.X;
                    state.Yaw = entity.Rotation.Y;
                    state.HeadYaw = entity.HeadRotation;
                    state.Grounded = grounded;
                    state.TicksSinceMovementUpdate = 0;
                }

                if (movement is not null && (movementUpdate || isTnt)) {
                    float motionX = movement.Motion.X;
                    float motionY = movement.Motion.Y;
                    float motionZ = movement.Motion.Z;
                    float motionDeltaX = motionX - state.MotionX;
                    float motionDeltaY = motionY - state.MotionY;
                    float motionDeltaZ = motionZ - state.MotionZ;
                    float motionDifference = motionDeltaX * motionDeltaX + motionDeltaY * motionDeltaY + motionDeltaZ * motionDeltaZ;
                    bool sendMotion = isTnt
                        ? movementUpdate || (motionDifference > TntMotionStopSquared &&
                            motionX * motionX + motionY * motionY + motionZ * motionZ <= TntMotionStopSquared)
                        : motionDifference > 1e-7f || (motionDifference > 0 && motionX == 0 && motionY == 0 && motionZ == 0);
                    if (sendMotion) {
                        SetActorMotionPacket motionPacket = motionPacketPool.TryPop(out SetActorMotionPacket? pooledMotion)
                            ? pooledMotion
                            : new();
                        motionPacket.TargetRuntimeId = entity.RuntimeId;
                        motionPacket.Motion.X = motionX;
                        motionPacket.Motion.Y = motionY;
                        motionPacket.Motion.Z = motionZ;
                        motionPacket.Tick = 0;
                        movementPackets.Add(motionPacket);
                        state.MotionX = motionX;
                        state.MotionY = motionY;
                        state.MotionZ = motionZ;
                    }
                }
            }

            if (state.Seen != renderPass) {
                state.Seen = renderPass;
                seenCount++;
            }
            if (!state.RidingLinkSent && entity.Riding is not null) anyRider = true;
            if (movementPackets.Count >= MovementPacketsPerBatch) FlushMovementPackets();
        }

        if (anyRider) {
            foreach (Entity entity in entities) {
                if (entity.Riding is not { } riding ||
                    !renderedEntities.TryGetValue(entity.RuntimeId, out EntityRenderState? riderState) ||
                    riderState.RidingLinkSent || !renderedEntities.ContainsKey(riding.Vehicle.RuntimeId))
                    continue;

                send(new SetActorLinkPacket {
                    Link = new ActorLink {
                        TargetA = riding.Vehicle.UniqueId,
                        TargetB = entity.UniqueId,
                        Type = ActorLinkType.Riding,
                        Immediate = true
                    }
                });
                send(riding.CreatePositionUpdate());
                riderState.RidingLinkSent = true;
            }
        }

        FlushMovementPackets();

        if (seenCount == renderedEntities.Count) return;

        removedEntities.Clear();
        foreach ((ulong runtimeId, EntityRenderState state) in renderedEntities) {
            if (state.Seen != renderPass) {
                send(new RemoveActorPacket { ActorId = state.Entity.UniqueId });
                removedEntities.Add(runtimeId);
            }
        }
        foreach (ulong runtimeId in removedEntities) {
            renderedEntities.Remove(runtimeId);
            visibleEntityIds.TryRemove(runtimeId, out _);
        }
        if (renderedEntities.Count == 0) renderedEntities.Clear();
        else if (removedEntities.Count > renderedEntities.Count) renderedEntities.TrimExcess();
    }

    void FlushMovementPackets() {
        if (movementPackets.Count == 0) return;

        using ProfilerZone profile = Profiler.Zone("PlayerRendering.FlushMovementPackets");

        try {
            player.SendPacket(CollectionsMarshal.AsSpan(movementPackets), reliable: false);
        } finally {
            foreach (DataPacket packet in movementPackets) {
                if (packet is MoveActorDeltaPacket movement) movementPacketPool.Push(movement);
                else if (packet is MoveActorAbsolutePacket playerMovement) playerMovementPacketPool.Push(playerMovement);
                else if (packet is SetActorMotionPacket motion) motionPacketPool.Push(motion);
            }
            movementPackets.Clear();
        }
    }

    void RetryDeferredChunks(long deadline) {
        if (deferredHead >= deferredChunks.Count) return;

        using ProfilerZone profile = Profiler.Zone("PlayerRendering.RetryDeferredChunks");
        int retries = Math.Min(deferredChunks.Count - deferredHead, ChunksPerTick);
        int write = deferredHead;
        int read = deferredHead;
        while (read < deferredChunks.Count && retries > 0) {
            long hash = deferredChunks[read];
            GetPosition(hash, out int x, out int z);
            if (!ChunkInRange(x, z)) {
                requestedChunks.Remove(hash);
                read++;
                continue;
            }

            if (Stopwatch.GetTimestamp() >= deadline) break;

            retries--;
            if (player.Dimension.Request(x, z) == ChunkRequestStatus.QueueFull) {
                deferredChunks[write++] = hash;
            } else {
                pendingChunks.Add(hash);
            }
            read++;
        }

        if (write == deferredHead) {
            deferredHead = read;
            if (deferredHead >= deferredChunks.Count) {
                deferredChunks.Clear();
                deferredHead = 0;
            } else if (deferredHead >= 256 && deferredHead * 2 >= deferredChunks.Count) {
                deferredChunks.RemoveRange(0, deferredHead);
                deferredHead = 0;
            }
        } else if (write < read) {
            int tail = deferredChunks.Count - read;
            if (tail > 0) {
                Span<long> span = CollectionsMarshal.AsSpan(deferredChunks);
                span.Slice(read, tail).CopyTo(span.Slice(write));
            }
            deferredChunks.RemoveRange(write + tail, read - write);
            if (deferredHead >= 256 && deferredHead * 2 >= deferredChunks.Count) {
                deferredChunks.RemoveRange(0, deferredHead);
                deferredHead = 0;
            }
        }
    }

    void RequestChunks(long deadline) {
        if (ringRadius > viewDistance) return;

        using ProfilerZone profile = Profiler.Zone("PlayerRendering.RequestChunks");
        int requests = 0;
        int checkedCount = 0;
        while (requests < ChunksPerTick) {
            if ((checkedCount & 31) == 0 && Stopwatch.GetTimestamp() >= deadline) break;
            if (!NextPosition(out int x, out int z)) break;

            checkedCount++;
            long hash = HashChunk(x, z);
            if (loadedChunks.Contains(hash) || !requestedChunks.Add(hash)) continue;

            requests++;
            if (player.Dimension.Request(x, z) == ChunkRequestStatus.QueueFull) {
                deferredChunks.Add(hash);
            } else {
                pendingChunks.Add(hash);
            }
            if (Stopwatch.GetTimestamp() >= deadline) break;
        }
    }

    internal bool SendReadyChunk() {
        int pendingCount = pendingChunks.Count - pendingHead;
        ulong tick = player.Dimension.TickValue;
        if (Volatile.Read(ref spawnReady) == 0 || player.Disposed || pendingCount == 0 ||
            chunkSendBlockedTick == tick)
            return false;

        if (chunkSendTick != tick) {
            chunkSendTick = tick;
            chunksSentThisTick = 0;
        }
        if (chunksSentThisTick >= ChunkSendsPerTick) {
            chunkSendBlockedTick = tick;
            return false;
        }

        using ProfilerZone profile = Profiler.Zone("PlayerRendering.SendReadyChunk");
        ulong queuedSendBytes = player.Network.GetQueuedSendBytes(player);
        if (queuedSendBytes >= MaximumOutgoingBufferedBytes) {
            chunkSendBlockedTick = tick;
            return false;
        }

        int index = pendingHead;
        int checks = Math.Min(pendingCount, PendingChecksPerTick);
        while (checks > 0 && pendingHead < pendingChunks.Count) {
            if (index >= pendingChunks.Count) index = pendingHead;

            long hash = pendingChunks[index];
            GetPosition(hash, out int x, out int z);
            checks--;

            if (!ChunkInRange(x, z)) {
                RemovePending(ref index, hash);
                continue;
            }

            Chunk? chunk = player.Dimension.GetChunk(x, z);
            if (chunk is null) {
                index++;
                continue;
            }

            SendPublisherUpdate();

            long sendStart = Stopwatch.GetTimestamp();
            try {
                SendChunk(chunk);
            } finally {
                long elapsed = Stopwatch.GetTimestamp() - sendStart;
                if (player.Dimension.World is { } world) world.ChunkSendBudgetRemaining -= elapsed;
                else player.Dimension.ChunkSendBudgetRemaining -= elapsed;
            }
            chunksSentThisTick++;
            loadedChunks.Add(hash);
            player.Dimension.AddChunkViewer(player, x, z);
            RemovePending(ref index, hash);
            return true;
        }

        chunkSendBlockedTick = tick;
        return false;
    }

    void SendPublisherUpdate() {
        if (publisherChunkX == chunkX && publisherChunkZ == chunkZ && publisherViewDistance == viewDistance) {
            return;
        }

        publisherPosition.X = (int)MathF.Floor(player.Position.X);
        publisherPosition.Y = (int)MathF.Floor(player.Position.Y);
        publisherPosition.Z = (int)MathF.Floor(player.Position.Z);
        publisherPacket.Position = publisherPosition;
        publisherPacket.Radius = ChunkViewMath.PublisherRadiusBlocks(viewDistance);
        player.SendPacket(publisherPacket);
        publisherChunkX = chunkX;
        publisherChunkZ = chunkZ;
        publisherViewDistance = viewDistance;
    }

    void RemoveOutOfRangeChunks() {
        using ProfilerZone profile = Profiler.Zone("PlayerRendering.RemoveOutOfRangeChunks");
        removedChunks.Clear();
        foreach (long hash in loadedChunks) {
            GetPosition(hash, out int x, out int z);
            if (!ChunkInRange(x, z)) removedChunks.Add(hash);
        }

        if (removedChunks.Count > 0) {
            foreach (long hash in removedChunks) loadedChunks.Remove(hash);
            player.Dimension.RemoveChunkViewers(player, CollectionsMarshal.AsSpan(removedChunks));
        }

        CompactOutOfRange(pendingChunks, ref pendingHead);
        CompactOutOfRange(deferredChunks, ref deferredHead);
    }

    void CompactOutOfRange(List<long> chunks, ref int head) {
        if (head >= chunks.Count) {
            chunks.Clear();
            head = 0;
            return;
        }

        int write = 0;
        for (int read = head; read < chunks.Count; read++) {
            long hash = chunks[read];
            GetPosition(hash, out int x, out int z);
            if (ChunkInRange(x, z)) chunks[write++] = hash;
            else requestedChunks.Remove(hash);
        }

        if (write < chunks.Count) chunks.RemoveRange(write, chunks.Count - write);
        head = 0;
    }

    void SendUnload(int x, int z) {
        ChunkSendResources resources = chunkSendResources ??= new();
        resources.Position.X = x;
        resources.Position.Z = z;
        resources.Packet.Position = resources.Position;
        resources.Packet.DimensionId = player.Dimension.RuntimeId;
        resources.Packet.SubChunkCount = 0;
        resources.Packet.SerializedChunkData = ReadOnlyMemory<byte>.Empty;
        player.SendPacket(resources.Packet);
    }

    void SendChunk(Chunk chunk) {
        using ProfilerZone profile = Profiler.Zone("PlayerRendering.SendChunk");
        bool cacheable = chunk.blockActors is null or { Count: 0 };
        if (cacheable && chunk.CachedNetworkPacket is { } cached && chunk.CachedNetworkRevision == chunk.Revision) {
            player.Network.SendPreparedPacket(player, cached);
            return;
        }

        ChunkSendResources resources = chunkSendResources ??= new();
        var dimension = player.Dimension;
        int minimumSubChunkY = dimension.MinimumY >> 4;
        int dimensionSubChunkCount = dimension.HeightRange >> 4;
        int defaultBiome = dimension.CustomDefinition?.DefaultBiomeId ?? 0;
        int subChunkCount = chunk.GetSubChunkSendCount(minimumSubChunkY, dimensionSubChunkCount);
        while (true) {
            resources.Stream.Offset = 0;
            BinaryWriter writer = resources.Stream.GetWriter();
            try {
                chunk.Serialize(
                    ref writer,
                    minimumSubChunkY,
                    subChunkCount,
                    dimensionSubChunkCount,
                    defaultBiome
                );
                break;
            } catch (ArgumentOutOfRangeException) {
                int capacity = resources.Stream.Buffer.Length;
                if (capacity >= MaximumChunkDataCapacity) {
                    throw new InvalidDataException("Chunk payload exceeds the maximum Bedrock packet size.");
                }

                ((IDisposable)resources.Stream).Dispose();
                resources.Stream = BinaryStream.Rent(Math.Min(capacity * 2, MaximumChunkDataCapacity));
            }
        }

        resources.Position.X = chunk.X;
        resources.Position.Z = chunk.Z;
        resources.Packet.Position = resources.Position;
        resources.Packet.DimensionId = player.Dimension.RuntimeId;
        resources.Packet.SubChunkCount = (uint)subChunkCount;
        resources.Packet.SerializedChunkData = resources.Stream.Buffer[..resources.Stream.Offset];
        try {
            if (cacheable) {
                byte[] prepared = player.Network.PreparePacket(resources.Packet);
                chunk.CachedNetworkPacket = prepared;
                chunk.CachedNetworkRevision = chunk.Revision;
                player.Network.SendPreparedPacket(player, prepared);
            } else {
                player.SendPacket(resources.Packet);
            }
        } finally {
            resources.Packet.SerializedChunkData = ReadOnlyMemory<byte>.Empty;
        }
    }

    void RemovePending(ref int index, long hash) {
        requestedChunks.Remove(hash);
        if (index == pendingHead) {
            pendingHead++;
            index = pendingHead;
        } else if (index - pendingHead < pendingChunks.Count - 1 - index) {
            Span<long> span = CollectionsMarshal.AsSpan(pendingChunks);
            span.Slice(pendingHead, index - pendingHead).CopyTo(span.Slice(pendingHead + 1));
            pendingHead++;
            index++;
        } else {
            pendingChunks.RemoveAt(index);
        }

        if (pendingHead >= pendingChunks.Count) {
            pendingChunks.Clear();
            pendingHead = 0;
            index = 0;
        } else if (pendingHead >= 256 && pendingHead * 2 >= pendingChunks.Count) {
            pendingChunks.RemoveRange(0, pendingHead);
            index -= pendingHead;
            pendingHead = 0;
        }
    }

    bool NextPosition(out int x, out int z) {
        while (ringRadius <= viewDistance) {
            if (ringRadius == 0) {
                ringRadius = 1;
                ringIndex = 0;
                x = chunkX;
                z = chunkZ;
                return true;
            }

            int radius = ringRadius;
            int sideLength = radius * 2;
            int perimeterLength = radius * 8;
            if (ringIndex >= perimeterLength) {
                ringRadius++;
                ringIndex = 0;
                continue;
            }

            int index = ringIndex++;
            if (index < sideLength) {
                x = chunkX - radius + index;
                z = chunkZ - radius;
            } else if (index < sideLength * 2) {
                x = chunkX + radius;
                z = chunkZ - radius + index - sideLength;
            } else if (index < sideLength * 3) {
                x = chunkX + radius - (index - sideLength * 2);
                z = chunkZ + radius;
            } else {
                x = chunkX - radius;
                z = chunkZ + radius - (index - sideLength * 3);
            }

            return true;
        }

        x = 0;
        z = 0;
        return false;
    }

    void ResetRing() {
        ringRadius = 0;
        ringIndex = 0;
    }

    bool ChunkInRange(int x, int z) {
        long dx = (long)x - chunkX;
        long dz = (long)z - chunkZ;
        return Math.Max(Math.Abs(dx), Math.Abs(dz)) <= viewDistance;
    }

    static long HashChunk(int x, int z) => ((long)x << 32) | (uint)z;

    static void GetPosition(long hash, out int x, out int z) {
        x = (int)(hash >> 32);
        z = (int)hash;
    }

    sealed class ChunkSendResources {
        internal BinaryStream Stream = BinaryStream.Rent(ChunkDataCapacity);
        internal readonly ChunkPos Position = new();
        internal readonly LevelChunkPacket Packet = new();
    }
}
