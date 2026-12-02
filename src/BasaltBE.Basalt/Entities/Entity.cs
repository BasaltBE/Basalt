using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Entities.Attributes;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Events.Entities;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Network;
using BasaltBE.Nbt.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Types;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Basalt.Worlds.Dimensions.Types;
using BasaltBE.Basalt.Blocks.Traits;
using BasaltBE.Basalt.Warmup;
using System.Numerics;
using BasaltBE.Basalt.Worlds.Dimensions.Chunks;

namespace BasaltBE.Basalt.Entities;

[Warmup]
public class Entity {
    private static long nextUniqueId;
    private static long nextRuntimeId = 0;
    internal const int VoidDepth = 17;
    private const float VoidDamage = 4;
    private const ulong VoidDamageInterval = 10;
    private ulong nextVoidDamageTick;
    EntityTrait[]? traits;
    internal EntityMovementTrait? Movement;
    internal EntityRidingTrait? Riding;
    public readonly EntityAttributes Attributes = new();
    public readonly ActorFlags Flags = new();
    public readonly Vec3 Position = new();
    public readonly float HeadOffset;
    public readonly Vec2 Rotation = new();
    public float HeadRotation;
    internal Dimension? SpawnedDimension;
    internal ulong DeathDespawnTick;
    internal ulong PanicUntil;
    internal string? PanicCause;
    internal ulong SimulationAge;
    internal long SpatialChunk;
    internal int SpatialSlot = -1;
    internal long SpatialCell;
    internal int SpatialCellSlot = -1;
    internal bool SpatialDirty;
    public bool Dead;
    public bool Persistent { get; init; } = true;
    public bool Invulnerable;
    internal float Scale = 1;
    public float CollisionWidth = 0.6f;
    public float CollisionHeight = 1.8f;
    Vector3 fluidPosition;
    float fluidHeight;
    float fluidWidth;
    float fluidEyeHeight;
    Dimension? fluidDimension;
    FluidContact fluidContact;
    Chunk? fluidChunk;
    long fluidRevision;
    float adultCollisionWidth;
    float adultCollisionHeight;

    public Entity(EntityType? type = null, float headOffset = 0) {
        if (!float.IsFinite(headOffset) || headOffset < 0) throw new ArgumentOutOfRangeException(nameof(headOffset));

        HeadOffset = headOffset;
        Type = type;
        if (type?.PropertiesPayload?.Components.CollisionBox is { } collision) {
            if (collision.Width is double width && double.IsFinite(width) && width > 0 && width <= 64) CollisionWidth = (float)width;
            if (collision.Height is double height && double.IsFinite(height) && height > 0 && height <= 64)
                CollisionHeight = (float)height;
        }
        if (this is ItemEntity || type?.Identifier == "minecraft:xp_orb") CollisionWidth = CollisionHeight = 0.25f;
        adultCollisionWidth = CollisionWidth;
        adultCollisionHeight = CollisionHeight;
        if (this is not Player) {
            Flags.CollisionWidth = CollisionWidth;
            Flags.CollisionHeight = CollisionHeight;
        }

        traits = EntityPalette.CreateTraits(this, type);
        if (traits is not null) {
            foreach (EntityTrait trait in traits) CacheTrait(trait, true);
            foreach (EntityTrait trait in traits) trait.OnAdd();
        }
    }

    public Entity(string identifier, float headOffset = 0)
        : this(Resolve(identifier), headOffset) {
    }

    private static EntityType Resolve(string identifier) {
        ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
        return EntityPalette.Find(identifier)
            ?? throw new KeyNotFoundException($"Entity type '{identifier}' was not found.");
    }

    internal CompoundTag? StorageTag;
    internal Dimension? StorageOwner;
    internal long? StorageId;
    internal long? RidingVehicleStorageId;

    public long UniqueId = Interlocked.Increment(ref nextUniqueId);
    public ulong RuntimeId = checked((ulong)Interlocked.Increment(ref nextRuntimeId));
    /// <summary>Number of ticks between movement updates sent to clients.</summary>
    public int MovementUpdateInterval = 3;
    public EntityType? Type;

    /// <summary>
    /// Returns the entity's feet position. !! Not a snapshot. !!
    /// </summary>
    public Vec3 GetPosition() => Position;

    public Vec3 GetLookDirection() {
        if (!float.IsFinite(Rotation.X) || !float.IsFinite(Rotation.Y))
            throw new InvalidOperationException("Entity rotation must be finite.");

        float pitch = Rotation.X * (MathF.PI / 180);
        float yaw = Rotation.Y * (MathF.PI / 180);
        float horizontal = MathF.Cos(pitch);
        return new Vec3 {
            X = -MathF.Sin(yaw) * horizontal,
            Y = -MathF.Sin(pitch),
            Z = MathF.Cos(yaw) * horizontal
        };
    }

    public Vec2 GetRotationTo(Vec3 target) {
        ArgumentNullException.ThrowIfNull(target);
        Vec3 head = GetHeadPosition();
        return GetRotationFromDirection(new Vec3 {
            X = target.X - head.X,
            Y = target.Y - head.Y,
            Z = target.Z - head.Z
        });
    }

    public static Vec2 GetRotationFromDirection(Vec3 direction) {
        ArgumentNullException.ThrowIfNull(direction);
        if (!float.IsFinite(direction.X) || !float.IsFinite(direction.Y) || !float.IsFinite(direction.Z))
            throw new ArgumentOutOfRangeException(nameof(direction));

        float scale = Math.Max(MathF.Abs(direction.X), Math.Max(MathF.Abs(direction.Y), MathF.Abs(direction.Z)));
        if (scale == 0) throw new ArgumentException("Direction must not be zero.", nameof(direction));
        float x = direction.X / scale;
        float y = direction.Y / scale;
        float z = direction.Z / scale;
        float horizontal = MathF.Sqrt(x * x + z * z);

        return new Vec2 {
            X = -MathF.Atan2(y, horizontal) * (180 / MathF.PI),
            Y = MathF.Atan2(-x, z) * (180 / MathF.PI)
        };
    }

    /// <summary>
    /// Returns a new head-position snapshot.
    /// </summary>
    public Vec3 GetHeadPosition() => new() { X = Position.X, Y = Position.Y + HeadOffset, Z = Position.Z };

    public BlockRaycastHit? GetBlockFromViewDirection(BlockRaycastOptions? options = null) =>
        GetRaycastDimension().GetBlockFromRay(GetEyePosition(), GetLookDirection(), options);

    public IReadOnlyList<EntityRaycastHit> GetEntitiesFromViewDirection(EntityRaycastOptions? options = null) =>
        GetRaycastDimension().GetEntitiesFromRay(GetEyePosition(), GetLookDirection(), options, excluded: this);

    Vec3 GetEyePosition() => new() { X = Position.X, Y = Position.Y + GetEyeHeight(), Z = Position.Z };

    Dimension GetRaycastDimension() =>
        (this is Player player ? player.Dimension : SpawnedDimension)
        ?? throw new InvalidOperationException("The entity is not spawned in a dimension.");

    public float GetCollisionHeight() {
        if (this is Player) {
            if (Flags.Get(ActorFlag.Swimming) || Flags.Get(ActorFlag.Crawling)) return 0.6f;
            if (Flags.Get(ActorFlag.Sneaking)) return 1.5f;
        }

        return CollisionHeight;
    }

    public float GetEyeHeight() {
        if (this is Player) {
            if (Flags.Get(ActorFlag.Swimming) || Flags.Get(ActorFlag.Crawling)) return 0.4f;
            if (Flags.Get(ActorFlag.Sneaking)) return 1.27f;
        }

        return HeadOffset > 0 ? HeadOffset : CollisionHeight * 0.85f;
    }

    public FluidContact GetFluidContact() {
        float height = GetCollisionHeight();
        float eyeHeight = GetEyeHeight();
        Vector3 position = new(Position.X, Position.Y, Position.Z);
        Dimension? dimension = this is Player player ? player.Dimension : SpawnedDimension;
        bool sameBounds = fluidPosition == position && fluidHeight == height && fluidEyeHeight == eyeHeight &&
            fluidWidth == CollisionWidth && ReferenceEquals(fluidDimension, dimension);
        bool unchanged = sameBounds && fluidChunk is not null && fluidRevision == fluidChunk.Revision &&
            ReferenceEquals(fluidChunk, dimension?.GetChunk((int)MathF.Floor(position.X) >> 4, (int)MathF.Floor(position.Z) >> 4));
        if (!unchanged) {
            fluidContact = dimension is not null
                ? FluidTrait.GetContact(dimension, position, CollisionWidth, height, eyeHeight, this is not Player)
                : default;
            fluidPosition = position;
            fluidHeight = height;
            fluidWidth = CollisionWidth;
            fluidEyeHeight = eyeHeight;
            fluidDimension = dimension;

            int minX = (int)MathF.Floor(position.X - CollisionWidth * 0.5f) - 1;
            int maxX = (int)MathF.Floor(position.X + CollisionWidth * 0.5f) + 1;
            int minZ = (int)MathF.Floor(position.Z - CollisionWidth * 0.5f) - 1;
            int maxZ = (int)MathF.Floor(position.Z + CollisionWidth * 0.5f) + 1;
            fluidChunk = (minX >> 4) == (maxX >> 4) && (minZ >> 4) == (maxZ >> 4)
                ? dimension?.GetChunk(minX >> 4, minZ >> 4) : null;
            fluidRevision = fluidChunk?.Revision ?? 0;
        }

        return fluidContact;
    }

    public void Spawn(Dimension dimension) {
        ArgumentNullException.ThrowIfNull(dimension);
        if (Type is null) throw new InvalidOperationException("An entity requires a type before it can spawn.");
        if (this is Player) throw new InvalidOperationException("Players are spawned through the network login flow.");
        dimension.AddEntity(this);
    }

    public void Despawn() {
        if (this is Player) throw new InvalidOperationException("Players are removed through the network connection.");
        SpawnedDimension?.RemoveEntity(this);
    }

    public void AddTrait(EntityTrait trait) {
        ArgumentNullException.ThrowIfNull(trait);
        if (!ReferenceEquals(trait.Entity, this)) throw new ArgumentException("Trait belongs to a different entity.", nameof(trait));
        if (GetTrait(trait.GetType()) is not null)
            throw new InvalidOperationException($"Entity already has trait '{trait.GetType()}'.");

        traits = traits is null ? [trait] : [.. traits, trait];
        CacheTrait(trait, true);

        trait.OnAdd();
    }

    public bool RemoveTrait<TTrait>() where TTrait : EntityTrait {
        if (traits is null) return false;

        for (int i = 0; i < traits.Length; i++) {
            if (traits[i] is not TTrait) continue;

            EntityTrait removed = traits[i];
            if (traits.Length == 1) {
                traits = null;
            } else {
                EntityTrait[] reduced = new EntityTrait[traits.Length - 1];
                if (i > 0) Array.Copy(traits, 0, reduced, 0, i);
                if (i < reduced.Length) Array.Copy(traits, i + 1, reduced, i, reduced.Length - i);
                traits = reduced;
            }

            CacheTrait(removed, false);
            removed.OnRemove();
            return true;
        }

        return false;
    }

    public TTrait? GetTrait<TTrait>() where TTrait : EntityTrait {
        if (traits is null) return null;

        foreach (EntityTrait trait in traits) {
            if (trait is TTrait match) return match;
        }

        return null;
    }

    public void OnSpawn() => Dispatch(static trait => trait.OnSpawn());
    public void OnRespawn() => Dispatch(static trait => trait.OnRespawn());
    public void OnDespawn() => Dispatch(static trait => trait.OnDespawn());
    public void OnDeath() => Dispatch(static trait => trait.OnDeath());
    public void OnHurt() => Dispatch(static trait => trait.OnHurt());
    public virtual bool ConsumeExtraLife() => false;

    public virtual void OnDeath(EntityDeathEvent death) {
        if (traits is null) return;
        foreach (EntityTrait trait in traits) trait.OnDeath(death);
    }

    public void OnHurt(EntityHurtEvent hurt) {
        if (traits is null) return;
        foreach (EntityTrait trait in traits) trait.OnHurt(hurt);
    }
    public void OnMove() {
        if (SpawnedDimension is { } dimension) {
            dimension.World?.CheckOwnership();
            dimension.EntityIndex.Update(this);
        }
        Dispatch(static trait => trait.OnMove());
    }

    public void OnAttack() => Dispatch(static trait => trait.OnAttack());

    public void OnAttack(Entity target, ItemStack? item) {
        if (traits is null) return;
        foreach (EntityTrait trait in traits) trait.OnAttack(target, item);
    }

    public void OnUseItem(ItemStack? item) {
        if (traits is null) return;
        foreach (EntityTrait trait in traits) trait.OnUseItem(item);
    }

    public void OnUseItemOnBlock(ItemStack? item, BlockPermutation block, BlockPos position, byte face, Vec3 clickPosition) {
        if (traits is null) return;
        foreach (EntityTrait trait in traits) trait.OnUseItemOnBlock(item, block, position, face, clickPosition);
    }

    public void OnUseItemOnEntity(ItemStack? item, Entity target, Vec3 hitPosition) {
        if (traits is { } currentTraits)
            foreach (EntityTrait trait in currentTraits) trait.OnUseItemOnEntity(item, target, hitPosition);
        target.OnItemUsedOnEntity(this, item, hitPosition);
    }

    void OnItemUsedOnEntity(Entity user, ItemStack? item, Vec3 hitPosition) {
        if (traits is null) return;
        foreach (EntityTrait trait in traits) trait.OnItemUsedOnEntity(user, item, hitPosition);
    }

    public virtual void Tick() {
        using ProfilerZone profile = Profiler.Zone("Entity.Tick");
        SimulationAge++;
        if (SpawnedDimension is not { } voidDimension || Position.Y >= voidDimension.MinimumY - VoidDepth) {
            nextVoidDamageTick = 0;
        } else if (!Dead && SimulationAge >= nextVoidDamageTick) {
            nextVoidDamageTick = SimulationAge + VoidDamageInterval;
            if (this is Player voidPlayer) {
                if (voidPlayer.GameType is GameType.Survival or GameType.Adventure)
                    GetTrait<EntityHealthTrait>()?.ApplyDamage(VoidDamage, EntityDamageCause.Void);
                if (Dead) return;
            } else {
                bool canceled = false;
                if (voidDimension.Events is { } events && events.HasSubscribers<EntityHurtEvent>()) {
                    EntityHurtEvent hurt = new(this, null, VoidDamage, EntityDamageCause.Void);
                    events.Emit(hurt);
                    canceled = hurt.IsCanceled();
                }

                if (!ReferenceEquals(SpawnedDimension, voidDimension)) return;
                if (!canceled && Position.Y < voidDimension.MinimumY - VoidDepth) {
                    Despawn();
                    return;
                }
            }
        }

        if (traits is { } currentTraits) {
            foreach (EntityTrait trait in currentTraits) trait.Tick();
        }
        if (this is ItemEntity item) item.TickItem();

        if (this is Player player) {
            if (!player.Spawned || player.Disposed) return;

            ulong tick = player.Movement?.InputTick ?? 0;
            if (Attributes.CreateUpdate(RuntimeId, tick: tick) is { } playerAttributes)
                player.Dimension.Broadcast(playerAttributes, entity: player);
            if (Flags.Dirty) player.Dimension.Broadcast(Flags.CreateUpdate(RuntimeId, tick), entity: player);
            bool permissionsChanged = Volatile.Read(ref player.Permissions.Dirty);
            if (permissionsChanged) Volatile.Write(ref player.Permissions.Dirty, false);
            if (player.Abilities.Dirty || permissionsChanged)
                player.Dimension.Broadcast(player.Abilities.CreateUpdate(UniqueId, player.Permissions), entity: player);
            if (permissionsChanged) {
                var commands = player.Network.Server.Commands.GetCatalog(player.Permissions);
                player.Network.SendPreparedPacket(player, commands.Payload);
            }
            return;
        }

        if (SpawnedDimension is not { } dimension) return;
        if (Attributes.CreateUpdate(RuntimeId) is { } attributes) dimension.Broadcast(attributes, this);
        if (Flags.Dirty) dimension.Broadcast(Flags.CreateUpdate(RuntimeId), this);
    }

    public void SetFlag(ActorFlag flag, bool enabled) {
        Flags.Set(flag, enabled);
        if (flag == ActorFlag.Baby) SetScale(enabled ? 0.5f : 1);
    }

    internal void SetScale(float scale) {
        if (!float.IsFinite(scale) || scale <= 0) throw new ArgumentOutOfRangeException(nameof(scale));
        if (Scale == scale) return;

        Scale = scale;
        CollisionWidth = adultCollisionWidth * scale;
        CollisionHeight = adultCollisionHeight * scale;
        Flags.CollisionWidth = adultCollisionWidth;
        Flags.CollisionHeight = adultCollisionHeight;
        Flags.SetScale(scale);
    }

    public virtual void Read(CompoundTag entityTag) {
        ArgumentNullException.ThrowIfNull(entityTag);
        if (traits is null) return;

        foreach (EntityTrait trait in traits) trait.Read(entityTag);
    }

    public virtual void Write(CompoundTag entityTag) {
        ArgumentNullException.ThrowIfNull(entityTag);
        if (traits is null) return;

        foreach (EntityTrait trait in traits) trait.Write(entityTag);
    }

    void CacheTrait(EntityTrait trait, bool added) {
        if (trait is EntityMovementTrait movement) Movement = added ? movement : null;
        else if (trait is EntityRidingTrait riding) Riding = added ? riding : null;
        else if (trait is PlayerChunkRenderingTrait rendering && this is Player player) player.ChunkRendering = added ? rendering : null;
    }

    void Dispatch(Action<EntityTrait> callback) {
        if (traits is null) return;

        foreach (EntityTrait trait in traits) callback(trait);
    }

    EntityTrait? GetTrait(Type traitType) {
        if (traits is null) return null;

        foreach (EntityTrait trait in traits) {
            if (trait.GetType() == traitType) return trait;
        }

        return null;
    }
}
