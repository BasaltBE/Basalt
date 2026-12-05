using System.Numerics;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Geometry;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Enchantments.Vanilla;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Nbt.Types;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Entities.Traits;

[EntityTraitAppliesTo(Identifiers = [
    "minecraft:arrow", "minecraft:egg", "minecraft:ender_pearl", "minecraft:eye_of_ender_signal",
    "minecraft:snowball", "minecraft:wind_charge_projectile", "minecraft:splash_potion", "minecraft:lingering_potion",
    "minecraft:thrown_trident"
])]
public sealed partial class ProjectileTrait(Entity entity) : EntityTrait(entity) {
    private const float ArrowGravity = 0.05f;
    private const float ThrowableGravity = 0.03f;
    private const float PotionGravity = 0.05f;
    private const float EnderPearlGravity = 0.025f;
    private const float EyeFlightHeight = 10;
    private const float AirDrag = 0.01f;
    private const float ThrowableWaterDrag = 0.2f;
    private const float ArrowWaterDrag = 0.4f;
    private const int OwnerGraceTicks = 5;
    private const int MaximumLifeTicks = 6000;
    private const int ArrowGroundLifetimeTicks = 6000;
    private const float MaximumSpeed = 64;
    private const float MinimumPlayerFlightRange = 256;
    private const float WindChargeRadius = 4;
    private EntityMovementTrait? movement;
    private Entity? owner;
    private Dimension? flightDimension;
    private int life;
    private int ownerGraceTicks;
    private float eyeLaunchY;
    private bool inGround;
    private bool critical;
    internal bool Pickup = true;
    internal int Piercing;
    private int piercedCount;
    private HashSet<ulong>? piercedEntities;
    private float damage = 2;
    private float knockback;
    private int ignitionTicks;
    private uint? potionMetadata;
    private uint arrowMetadata;
    internal Vec3? SpawnPosition;
    internal ulong SpawnTick;

    public override void OnAdd() {
        Entity.CollisionWidth = 0.25f;
        Entity.CollisionHeight = 0.25f;
        Entity.MovementUpdateInterval = 1;
        Entity.SetFlag(ActorFlag.HasCollision, true);
        Entity.SetFlag(ActorFlag.HasGravity, true);
        if (Entity.Type?.Identifier is "minecraft:splash_potion" or "minecraft:lingering_potion") {
            SetPotion(0);
            Entity.SetFlag(ActorFlag.Lingering, Entity.Type.Identifier == "minecraft:lingering_potion");
        }
        movement = new EntityMovementTrait(Entity) { ProjectileControlled = true };
        Entity.AddTrait(movement);
    }

    public override void OnDespawn() {
        flightDimension?.PlayerProjectiles.Remove(this);
        flightDimension = null;
        owner = null;
    }

    public override void OnRemove() {
        flightDimension?.PlayerProjectiles.Remove(this);
        flightDimension = null;
    }

    public override void OnSpawn() {
        if (Entity.SpawnedDimension is not { } dimension) return;

        if (owner is Player || loyalty > 0 && tridentOwnerXuid is not null) {
            flightDimension = dimension;
            dimension.PlayerProjectiles.Add(this);
        }

        if (owner is null) return;

        SpawnPosition = new Vec3 { X = Entity.Position.X, Y = Entity.Position.Y, Z = Entity.Position.Z };
        SpawnTick = dimension.TickValue;
        Tick();
    }

    public override void Read(CompoundTag tag) {
        life = Math.Clamp((int)(tag.Get<ShortTag>("life")?.Value ?? 0), 0, MaximumLifeTicks);
        inGround = tag.Get<ByteTag>("inGround") is { Value: not 0 };
        critical = tag.Get<ByteTag>("IsCritical") is { Value: not 0 };
        Pickup = tag.Get<ByteTag>("pickup") is not { Value: 0 };
        if (Entity.Type?.Identifier == "minecraft:thrown_trident") ReadTrident(tag);
        if (potionMetadata is not null && tag.Get<ShortTag>("Potion") is { Value: >= 0 } potion)
            SetPotion((uint)potion.Value);
        if (Entity.Type?.Identifier == "minecraft:arrow" && tag.Get<ShortTag>("ArrowMetadata") is { Value: > 0 } arrow)
            SetArrowMetadata((uint)arrow.Value);

        Piercing = tag.Get<ByteTag>("PiercingLevel")?.Value ?? 0;
        piercedCount = Math.Min(Piercing, tag.Get<ByteTag>("PiercedCount")?.Value ?? 0);

        float savedDamage = tag.Get<FloatTag>("damage")?.Value ?? 2;
        damage = float.IsFinite(savedDamage) ? Math.Clamp(savedDamage, 0, 1000) : 2;

        knockback = Math.Clamp((int)(tag.Get<ByteTag>("Punch")?.Value ?? 0), 0, 32);
        ignitionTicks = Math.Clamp(tag.Get<ShortTag>("Fire")?.Value ?? 0, (short)0, short.MaxValue);

        Entity.SetFlag(ActorFlag.HasGravity, !inGround);
        Entity.SetFlag(ActorFlag.Critical, critical);
        if (inGround && movement is not null) movement.Motion.X = movement.Motion.Y = movement.Motion.Z = 0;
    }

    public override void Write(CompoundTag tag) {
        tag.Add("life", new ShortTag { Value = checked((short)Math.Min(life, short.MaxValue)) });
        tag.Add("inGround", new ByteTag { Value = inGround ? (byte)1 : (byte)0 });
        tag.Add("IsCritical", new ByteTag { Value = critical ? (byte)1 : (byte)0 });
        tag.Add("pickup", new ByteTag { Value = Pickup ? (byte)1 : (byte)0 });
        if (Piercing > 0) tag.Add("PiercingLevel", new ByteTag { Value = (byte)Piercing });
        if (piercedCount > 0) tag.Add("PiercedCount", new ByteTag { Value = (byte)piercedCount });
        tag.Add("damage", new FloatTag { Value = damage });
        if (potionMetadata is uint potion) tag.Add("Potion", new ShortTag { Value = (short)potion });
        if (arrowMetadata != 0) tag.Add("ArrowMetadata", new ShortTag { Value = (short)arrowMetadata });
        if (trident is not null) WriteTrident(tag);

        if (knockback > 0) tag.Add("Punch", new ByteTag { Value = (byte)Math.Min(knockback, byte.MaxValue) });
        if (ignitionTicks > 0) tag.Add("Fire", new ShortTag { Value = (short)Math.Min(ignitionTicks, short.MaxValue) });
    }

    internal void SetPotion(uint metadata) {
        potionMetadata = metadata < PotionPalette.Count ? metadata : 0;
        Entity.Flags.PotionAuxValue = (short)potionMetadata.Value;
        Entity.Flags.Dirty = true;
    }

    internal void SetArrowMetadata(uint metadata) {
        if (metadata == 0 || metadata > PotionPalette.Count) return;

        arrowMetadata = metadata;
        Entity.Flags.PotionAuxValue = (short)metadata;
        Entity.Flags.Dirty = true;
    }

    public void Launch(Entity shooter, Vec3 velocity, float arrowDamage = 2, int punch = 0, int flameTicks = 0, bool isCritical = false) {
        ArgumentNullException.ThrowIfNull(shooter);
        ArgumentNullException.ThrowIfNull(velocity);
        if (movement is null) throw new InvalidOperationException("Projectile movement is unavailable.");
        if (!float.IsFinite(velocity.X) || !float.IsFinite(velocity.Y) || !float.IsFinite(velocity.Z))
            throw new ArgumentOutOfRangeException(nameof(velocity));
        double speed = Math.Sqrt((double)velocity.X * velocity.X + (double)velocity.Y * velocity.Y + (double)velocity.Z * velocity.Z);
        if (speed == 0 || speed > MaximumSpeed)
            throw new ArgumentOutOfRangeException(nameof(velocity), $"Projectile speed must be greater than 0 and no more than {MaximumSpeed}.");

        owner = shooter;
        if (shooter is Player && Entity.SpawnedDimension is { } dimension) {
            flightDimension = dimension;
            dimension.PlayerProjectiles.Add(this);
        }
        ownerGraceTicks = OwnerGraceTicks;
        eyeLaunchY = Entity.Position.Y;
        damage = float.IsFinite(arrowDamage) ? Math.Clamp(arrowDamage, 0, 1000) : 2;
        knockback = Math.Clamp(punch, 0, 32);
        ignitionTicks = Math.Clamp(flameTicks, 0, short.MaxValue);
        critical = isCritical;
        inGround = false;
        life = 0;
        Entity.SetFlag(ActorFlag.Critical, critical);
        Entity.SetFlag(ActorFlag.HasGravity, Entity.Type?.Identifier != "minecraft:eye_of_ender_signal");
        movement.Motion.X = velocity.X;
        movement.Motion.Y = velocity.Y;
        movement.Motion.Z = velocity.Z;
        FaceMotion(new Vector3(velocity.X, velocity.Y, velocity.Z));
    }

    internal bool ContinuesOutsideSimulation(Dimension dimension) {
        if ((inGround && loyalty == 0) || PlayerOwner(dimension) is not { } player) return false;

        float range = Math.Max(MinimumPlayerFlightRange, (dimension.SimulationRadius + 1) * 16);
        float deltaX = player.Position.X - Entity.Position.X;
        float deltaZ = player.Position.Z - Entity.Position.Z;
        return deltaX * deltaX + deltaZ * deltaZ <= range * range;
    }

    private Player? PlayerOwner(Dimension dimension) {
        if (owner is Player { Dead: false, Disposed: false, Spawned: true } player &&
            player.SpawnedDimension == dimension && player.GameType != BasaltBE.Protocol.Enums.GameType.Spectator)
            return player;

        if (tridentOwnerXuid is not { } xuid ||
            dimension.World?.GetPlayerByXuid(xuid) is not { Dead: false, Disposed: false, Spawned: true } restored ||
            restored.SpawnedDimension != dimension || restored.GameType == BasaltBE.Protocol.Enums.GameType.Spectator)
            return null;

        owner = restored;
        return restored;
    }

    public override void Tick() {
        if (Entity.Dead || Entity.SpawnedDimension is not { } dimension || movement is null ||
            ++life > MaximumLifeTicks) {
            if (!Entity.Dead && Entity.SpawnedDimension is not null) Remove();
            return;
        }

        if (ownerGraceTicks > 0) ownerGraceTicks--;
        Player? tridentOwner = tridentOwnerXuid is not null ? PlayerOwner(dimension) : null;
        if (trident is not null && loyalty > 0 && (tridentHit || inGround || Entity.Position.Y < dimension.MinimumY - 8) &&
            tridentOwner is not null) {
            ReturnTrident(dimension, tridentOwner);
            return;
        }

        if (returningTrident) {
            returningTrident = false;
            Entity.Flags.OwnerUniqueId = -1;
            Entity.SetFlag(ActorFlag.ReturnTrident, false);
            Entity.SetFlag(ActorFlag.HasGravity, !inGround);
            Entity.SetFlag(ActorFlag.HasCollision, true);
        }

        if (inGround) {
            if (Entity.Type?.Identifier is "minecraft:arrow" or "minecraft:thrown_trident") {
                PickUp(dimension);
                if (life >= ArrowGroundLifetimeTicks) Remove();
            }
            return;
        }

        bool arrow = Entity.Type?.Identifier == "minecraft:arrow" || trident is not null;
        bool eye = Entity.Type?.Identifier == "minecraft:eye_of_ender_signal";
        if (eye && (life > 80 || Entity.Position.Y >= eyeLaunchY + EyeFlightHeight)) {
            if (Random.Shared.Next(5) != 0 && ItemPalette.Find("minecraft:ender_eye") is { } eyeItem) {
                ItemEntity drop = new(new ItemStack(eyeItem));
                drop.Position.X = Entity.Position.X;
                drop.Position.Y = Entity.Position.Y;
                drop.Position.Z = Entity.Position.Z;
                drop.Spawn(dimension);
            }
            ProjectileSound(dimension, "eyeofender.break");
            Remove();
            return;
        }

        bool water = Entity.GetFluidContact().WaterDepth > 0;
        Vector3 velocity = new(movement.Motion.X, movement.Motion.Y, movement.Motion.Z);
        if (water && trident is null) {
            float inertia = arrow ? 1 - ArrowWaterDrag : 1 - ThrowableWaterDrag;
            velocity.X *= inertia;
            velocity.Y *= inertia;
            velocity.Z *= inertia;
        }
        if (!arrow && !eye) {
            velocity.Y -= potionMetadata.HasValue ? PotionGravity :
                Entity.Type?.Identifier == "minecraft:ender_pearl" ? EnderPearlGravity : ThrowableGravity;
            if (!water) velocity *= 1 - AirDrag;
        }

        double speed = Math.Sqrt((double)velocity.X * velocity.X + (double)velocity.Y * velocity.Y + (double)velocity.Z * velocity.Z);
        if (speed > MaximumSpeed) velocity *= (float)(MaximumSpeed / speed);

        Vector3 start = new(Entity.Position.X, Entity.Position.Y + Entity.CollisionHeight * 0.5f, Entity.Position.Z);
        Vector3 end = start + velocity;
        if (!LoadFlightTerrain(dimension, start, end)) return;

        float? blockTime = FindBlockHit(dimension, start, end, out var hitBlock);
        while (!tridentHit && FindEntityHit(dimension, start, end, blockTime, out float entityTime) is { } target) {
            MoveToImpact(start, velocity, entityTime);
            if (!HitEntity(dimension, target, velocity)) return;
        }

        if (blockTime is { } hitTime) {
            MoveToImpact(start, velocity, hitTime);
            HitBlock(dimension, hitBlock);
            return;
        }

        Entity.Position.X = end.X;
        Entity.Position.Y = end.Y - Entity.CollisionHeight * 0.5f;
        Entity.Position.Z = end.Z;
        FaceMotion(velocity);
        Entity.OnMove();

        if (arrow) {
            if (!water) velocity *= 1 - AirDrag;
            velocity.Y -= ArrowGravity;
        }
        movement.Motion.X = velocity.X;
        movement.Motion.Y = velocity.Y;
        movement.Motion.Z = velocity.Z;
    }

    private void MoveToImpact(Vector3 start, Vector3 velocity, float time) {
        Entity.Position.X = start.X + velocity.X * time;
        Entity.Position.Y = start.Y + velocity.Y * time - Entity.CollisionHeight * 0.5f;
        Entity.Position.Z = start.Z + velocity.Z * time;
        Entity.OnMove();
    }

    private bool LoadFlightTerrain(Dimension dimension, Vector3 start, Vector3 end) {
        float radius = Entity.CollisionWidth * 0.5f;
        int minChunkX = (int)MathF.Floor(MathF.Min(start.X, end.X) - radius) >> 4;
        int maxChunkX = (int)MathF.Floor(MathF.Max(start.X, end.X) + radius) >> 4;
        int minChunkZ = (int)MathF.Floor(MathF.Min(start.Z, end.Z) - radius) >> 4;
        int maxChunkZ = (int)MathF.Floor(MathF.Max(start.Z, end.Z) + radius) >> 4;
        bool terrainReady = true;
        for (int x = minChunkX; x <= maxChunkX; x++) {
            for (int z = minChunkZ; z <= maxChunkZ; z++) {
                if (dimension.GetChunk(x, z) is not null) continue;

                dimension.Request(x, z);
                terrainReady = false;
            }
        }

        return terrainReady;
    }

    private float? FindBlockHit(Dimension dimension, Vector3 start, Vector3 end, out (int X, int Y, int Z) hitBlock) {
        hitBlock = default;
        float? nearest = null;
        float radius = Entity.CollisionWidth * 0.5f;
        float halfHeight = Entity.CollisionHeight * 0.5f;
        Vector3 delta = end - start;
        int x = (int)MathF.Floor(start.X);
        int y = (int)MathF.Floor(start.Y);
        int z = (int)MathF.Floor(start.Z);
        int stepX = Math.Sign(delta.X);
        int stepY = Math.Sign(delta.Y);
        int stepZ = Math.Sign(delta.Z);
        float deltaX = stepX == 0 ? float.PositiveInfinity : MathF.Abs(1 / delta.X);
        float deltaY = stepY == 0 ? float.PositiveInfinity : MathF.Abs(1 / delta.Y);
        float deltaZ = stepZ == 0 ? float.PositiveInfinity : MathF.Abs(1 / delta.Z);
        float nextX = stepX switch {
            > 0 => (x + 1 - start.X) / delta.X,
            < 0 => (start.X - x) / -delta.X,
            _ => float.PositiveInfinity
        };
        float nextY = stepY switch {
            > 0 => (y + 1 - start.Y) / delta.Y,
            < 0 => (start.Y - y) / -delta.Y,
            _ => float.PositiveInfinity
        };
        float nextZ = stepZ switch {
            > 0 => (z + 1 - start.Z) / delta.Z,
            < 0 => (start.Z - z) / -delta.Z,
            _ => float.PositiveInfinity
        };
        int rangeX = (int)MathF.Ceiling(radius);
        int rangeY = (int)MathF.Ceiling(halfHeight);
        int rangeZ = (int)MathF.Ceiling(radius);
        Span<BlockCollisionBox> boxes = stackalloc BlockCollisionBox[5];

        while (true) {
            for (int blockX = x - rangeX; blockX <= x + rangeX; blockX++) {
                for (int blockZ = z - rangeZ; blockZ <= z + rangeZ; blockZ++) {
                    bool loaded = dimension.GetChunk(blockX >> 4, blockZ >> 4) is not null;
                    for (int blockY = Math.Max(dimension.MinimumY, y - rangeY);
                        blockY <= Math.Min(dimension.MaximumY, y + rangeY);
                        blockY++) {
                        int count;
                        if (loaded) {
                            count = dimension.GetPermutation(blockX, blockY, blockZ).GetCollisionBoxes(boxes);
                        } else {
                            boxes[0] = new(0, 0, 0, 1, 1, 1);
                            count = 1;
                        }

                        for (int index = 0; index < count; index++) {
                            BlockCollisionBox box = boxes[index];
                            AxisAlignedBox bounds = new(
                                new Vector3(blockX + box.MinX, blockY + box.MinY, blockZ + box.MinZ),
                                new Vector3(blockX + box.MaxX, blockY + box.MaxY, blockZ + box.MaxZ)
                            );
                            if (!bounds.Expand(new Vector3(radius, halfHeight, radius))
                                    .IntersectsSegment(start, end, out float time, out _) ||
                                nearest is { } previous && time >= previous)
                                continue;

                            nearest = time;
                            hitBlock = (blockX, blockY, blockZ);
                        }
                    }
                }
            }

            float next = Math.Min(nextX, Math.Min(nextY, nextZ));
            if (next > 1 || float.IsPositiveInfinity(next)) return nearest;
            if (nextX <= nextY && nextX <= nextZ) {
                x += stepX;
                nextX += deltaX;
            } else if (nextY <= nextZ) {
                y += stepY;
                nextY += deltaY;
            } else {
                z += stepZ;
                nextZ += deltaZ;
            }
        }
    }

    private Entity? FindEntityHit(Dimension dimension, Vector3 start, Vector3 end, float? blockTime, out float nearest) {
        nearest = blockTime ?? 1;
        Entity? closest = null;
        float radius = Entity.CollisionWidth * 0.5f;
        float halfHeight = Entity.CollisionHeight * 0.5f;
        int minCellX = (int)MathF.Floor(Math.Min(start.X, end.X) - 1) >> 3;
        int maxCellX = (int)MathF.Floor(Math.Max(start.X, end.X) + 1) >> 3;
        int minCellZ = (int)MathF.Floor(Math.Min(start.Z, end.Z) - 1) >> 3;
        int maxCellZ = (int)MathF.Floor(Math.Max(start.Z, end.Z) + 1) >> 3;

        for (int x = minCellX; x <= maxCellX; x++) {
            for (int z = minCellZ; z <= maxCellZ; z++) {
                foreach (Entity other in dimension.EntityIndex.GetCellEntities(x, z)) {
                    if (ReferenceEquals(other, Entity) ||
                        ReferenceEquals(other, owner) && ownerGraceTicks > 0 ||
                        piercedEntities?.Contains(other.RuntimeId) == true ||
                        other.Dead || other.Type is null || other is ItemEntity ||
                        other.Type.Static || other.GetTrait<ProjectileTrait>() is not null ||
                        other is Player player && (!player.Spawned || player.Disposed))
                        continue;

                    float targetHeight = other.GetCollisionHeight();
                    float width = Math.Max(other.CollisionWidth, 0.25f) * 0.5f;
                    float height = Math.Max(targetHeight, 0.25f) * 0.5f;
                    AxisAlignedBox bounds = new(
                        new Vector3(other.Position.X - width, other.Position.Y + targetHeight * 0.5f - height,
                            other.Position.Z - width),
                        new Vector3(other.Position.X + width, other.Position.Y + targetHeight * 0.5f + height,
                            other.Position.Z + width)
                    );
                    if (!bounds.Expand(new Vector3(radius, halfHeight, radius))
                        .IntersectsSegment(start, end, out float time, out _))
                        continue;

                    if ((blockTime is { } block && time >= block) ||
                        (closest is not null && time >= nearest))
                        continue;

                    nearest = time;
                    closest = other;
                }
            }
        }

        return closest;
    }

    private bool HitEntity(Dimension dimension, Entity target, Vector3 velocity) {
        if (trident is not null) {
            HitWithTrident(dimension, target, velocity);
        } else if (potionMetadata is uint potion) {
            SplashPotion(dimension, potion, target);
        } else if (Entity.Type?.Identifier == "minecraft:ender_pearl") {
            TeleportOwner(dimension);
        } else if (Entity.Type?.Identifier == "minecraft:wind_charge_projectile") {
            WindBurst(dimension);
        } else if (Entity.Type?.Identifier == "minecraft:arrow") {
            int arrowDamage = (int)MathF.Ceiling(velocity.Length() * damage);
            if (critical) arrowDamage += Random.Shared.Next(arrowDamage / 2 + 2);
            Entity source = owner?.SpawnedDimension == dimension ? owner : Entity;
            bool damaged = target.GetTrait<EntityHealthTrait>()?.ApplyDamage(
                arrowDamage, EntityDamageCause.Projectile, source, ignitionTicks, velocity, bypassShield: Piercing > 0
            ) == true;
            if (damaged) {
                PunchEnchantment.OnArrowHit(dimension, target, velocity, knockback);
                if (arrowMetadata != 0) PotionPalette.Find(arrowMetadata - 1).Apply(target, 0.125f, 1, source);
            }
            ProjectileSound(dimension, "projectile.hit");
            if (damaged && piercedCount < Piercing) {
                piercedCount++;
                (piercedEntities ??= []).Add(target.RuntimeId);
                return true;
            }

            Remove();
        } else {
            ProjectileSound(dimension, "projectile.hit");
            if (Entity.Type?.Identifier == "minecraft:egg") Hatch(dimension);
            Remove();
        }
        return false;
    }

    private void HitBlock(Dimension dimension, (int X, int Y, int Z) hit) {
        if (trident is not null) {
            Stick();
            ProjectileSound(dimension, "item.trident.hit_ground");
            ChannelLightningRod(dimension, hit);
        } else if (potionMetadata is uint potion) SplashPotion(dimension, potion, null);
        else if (Entity.Type?.Identifier == "minecraft:ender_pearl") TeleportOwner(dimension);
        else if (Entity.Type?.Identifier == "minecraft:wind_charge_projectile") WindBurst(dimension);
        else if (Entity.Type?.Identifier == "minecraft:arrow") Stick();
        else {
            ProjectileSound(dimension, "projectile.hit");
            if (Entity.Type?.Identifier == "minecraft:egg") Hatch(dimension);
            Remove();
        }
    }

    private void SplashPotion(Dimension dimension, uint metadata, Entity? directHit) {
        PotionPalette.Potion potion = PotionPalette.Find(metadata);
        Entity? source = owner?.SpawnedDimension == dimension ? owner : null;
        Vec3 position = new() { X = Entity.Position.X, Y = Entity.Position.Y + Entity.CollisionHeight * 0.5f, Z = Entity.Position.Z };
        int color = unchecked((int)0xff000000) | potion.Color;
        dimension.Broadcast(new LevelEventPacket {
            EventId = (int)BasaltBE.Protocol.Enums.LevelEvent.ParticlesPotionSplash,
            Position = position,
            Data = color
        }, Entity);
        dimension.Broadcast(new PlaySoundPacket {
            Name = "random.glass", Position = position, Volume = 1, Pitch = 1
        }, position);

        if (potion.EffectId != 0 && Entity.Type?.Identifier == "minecraft:lingering_potion") {
            Entity cloud = new("minecraft:area_effect_cloud") { Persistent = false };
            cloud.Position.X = position.X;
            cloud.Position.Y = position.Y;
            cloud.Position.Z = position.Z;
            cloud.AddTrait(new PotionCloudTrait(cloud, potion, source, color));
            cloud.Spawn(dimension);
        } else if (potion.EffectId != 0 || metadata == 0) {
            if (metadata == 0 && directHit is null &&
                BlockPalette.FindDefaultPermutation("minecraft:air") is { } air) {
                int blockX = (int)MathF.Floor(position.X);
                int blockY = (int)MathF.Floor(position.Y);
                int blockZ = (int)MathF.Floor(position.Z);
                ReadOnlySpan<(int X, int Y, int Z)> offsets = [
                    (0, 0, 0), (0, 1, 0), (0, -1, 0), (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1)
                ];
                foreach ((int dx, int dy, int dz) in offsets) {
                    int x = blockX + dx;
                    int y = blockY + dy;
                    int z = blockZ + dz;
                    if (y < dimension.MinimumY || y > dimension.MaximumY ||
                        dimension.GetChunk(x >> 4, z >> 4) is null ||
                        dimension.GetPermutation(x, y, z).Identifier is not ("minecraft:fire" or "minecraft:soul_fire") ||
                        !dimension.SetPermutation(x, y, z, air))
                        continue;

                    dimension.BroadcastBlockUpdate(x, y, z, air);
                    dimension.UpdateNeighbors(x, y, z);
                }
            }

            int minCellX = (int)MathF.Floor(position.X - 4) >> 3;
            int maxCellX = (int)MathF.Floor(position.X + 4) >> 3;
            int minCellZ = (int)MathF.Floor(position.Z - 4) >> 3;
            int maxCellZ = (int)MathF.Floor(position.Z + 4) >> 3;
            List<Entity> targets = [];
            for (int x = minCellX; x <= maxCellX; x++) {
                for (int z = minCellZ; z <= maxCellZ; z++) {
                    targets.AddRange(dimension.EntityIndex.GetCellEntities(x, z));
                }
            }

            foreach (Entity target in targets) {
                if (target.Dead || target.SpawnedDimension != dimension ||
                    target is Player { GameType: BasaltBE.Protocol.Enums.GameType.Spectator } ||
                    target.GetTrait<EntityHealthTrait>() is not { } health)
                    continue;

                float deltaX = target.Position.X - position.X;
                float deltaY = target.Position.Y + target.GetCollisionHeight() * 0.5f - position.Y;
                float deltaZ = target.Position.Z - position.Z;
                float distanceSquared = deltaX * deltaX + deltaY * deltaY + deltaZ * deltaZ;
                bool direct = ReferenceEquals(target, directHit);
                if (!direct && (MathF.Abs(deltaY) > 2 || distanceSquared >= 16)) continue;

                if (metadata == 0) {
                    if (target.Flags.Get(ActorFlag.OnFire)) health.Extinguish();
                    if (target.Type?.Identifier is "minecraft:blaze" or "minecraft:enderman" or
                        "minecraft:snow_golem" or "minecraft:strider")
                        health.ApplyDamage(1, EntityDamageCause.Magic, source);
                } else {
                    float intensity = direct ? 1 : 1 - MathF.Sqrt(distanceSquared) * 0.25f;
                    potion.Apply(target, intensity, intensity, source);
                }
            }
        }

        Remove();
    }

    private void Stick() {
        inGround = true;
        life = 0;
        if (loyalty == 0) {
            flightDimension?.PlayerProjectiles.Remove(this);
            flightDimension = null;
        }

        Entity.SetFlag(ActorFlag.HasGravity, false);
        movement!.Motion.X = movement.Motion.Y = movement.Motion.Z = 0;
    }

    private void PickUp(Dimension dimension) {
        if (!Pickup) return;
        if (ItemPalette.Find("minecraft:arrow") is not { } arrow) return;

        foreach (Player player in dimension.GetPlayers()) {
            if (player.SpawnedDimension != dimension || !player.Spawned || player.Disposed || player.Dead) continue;
            if (trident is not null && owner is not null && !ReferenceEquals(player, owner)) continue;

            float dx = player.Position.X - Entity.Position.X;
            float dy = player.Position.Y - Entity.Position.Y;
            float dz = player.Position.Z - Entity.Position.Z;
            if (MathF.Abs(dy) > 2f || dx * dx + dz * dz > (trident is null ? 6.25f : 1)) continue;

            using Lock.Scope sync = player.Sync.EnterScope();
            if (player.SpawnedDimension != dimension || !player.Spawned || player.Disposed || player.Dead ||
                player.GetTrait<PlayerInventoryTrait>() is not { } inventory)
                continue;

            if (inventory.Inventory.AddItem(trident ?? new ItemStack(arrow, metadata: arrowMetadata)) is not null) continue;
            dimension.Broadcast(new TakeItemActorPacket {
                ItemRuntimeId = Entity.RuntimeId,
                ActorRuntimeId = player.RuntimeId
            }, Entity);
            ProjectileSound(dimension, "random.pop");
            Remove();
            return;
        }
    }

    private void TeleportOwner(Dimension dimension) {
        if (owner is not Player player || !player.Spawned || player.Disposed || player.Dead ||
            !ReferenceEquals(player.Dimension, dimension) ||
            !SpaceFree(dimension, player, Entity.Position.X, Entity.Position.Y, Entity.Position.Z)) {
            Remove();
            return;
        }

        player.Teleport(new Vec3 { X = Entity.Position.X, Y = Entity.Position.Y, Z = Entity.Position.Z });
        player.GetTrait<EntityHealthTrait>()?.ApplyDamage(5, EntityDamageCause.Unknown, player);
        ProjectileSound(dimension, "portal.travel");
        Remove();
    }

    private static bool SpaceFree(Dimension dimension, Player player, float x, float y, float z) {
        int blockX = (int)MathF.Floor(x);
        int blockY = (int)MathF.Floor(y);
        int blockZ = (int)MathF.Floor(z);
        float halfWidth = player.CollisionWidth * 0.5f;
        float height = player.GetCollisionHeight();
        int minX = (int)MathF.Floor(x - halfWidth);
        int maxX = (int)MathF.Floor(x + halfWidth);
        int minZ = (int)MathF.Floor(z - halfWidth);
        int maxZ = (int)MathF.Floor(z + halfWidth);
        int maxY = (int)MathF.Floor(y + height);
        Span<BlockCollisionBox> boxes = stackalloc BlockCollisionBox[5];

        if (blockY < dimension.MinimumY || maxY > dimension.MaximumY ||
            dimension.GetChunk(blockX >> 4, blockZ >> 4) is null)
            return false;
        for (int bx = minX; bx <= maxX; bx++) {
            for (int bz = minZ; bz <= maxZ; bz++) {
                if (dimension.GetChunk(bx >> 4, bz >> 4) is null) return false;
                for (int by = blockY; by <= maxY; by++) {
                    int count = dimension.GetPermutation(bx, by, bz).GetCollisionBoxes(boxes);
                    for (int i = 0; i < count; i++) {
                        BlockCollisionBox box = boxes[i];
                        if (x + halfWidth > bx + box.MinX && x - halfWidth < bx + box.MaxX &&
                            y + height > by + box.MinY && y < by + box.MaxY &&
                            z + halfWidth > bz + box.MinZ && z - halfWidth < bz + box.MaxZ)
                            return false;
                    }
                }
            }
        }

        return true;
    }

    private void WindBurst(Dimension dimension) {
        EmitWindBurst(dimension, Entity, WindChargeRadius);
        Remove();
    }

    internal static void EmitWindBurst(Dimension dimension, Entity source, float radius) {
        int minCellX = (int)MathF.Floor((source.Position.X - radius) / 8);
        int maxCellX = (int)MathF.Floor((source.Position.X + radius) / 8);
        int minCellZ = (int)MathF.Floor((source.Position.Z - radius) / 8);
        int maxCellZ = (int)MathF.Floor((source.Position.Z + radius) / 8);
        Vector3 origin = new(source.Position.X, source.Position.Y + source.GetCollisionHeight() * 0.5f, source.Position.Z);

        for (int x = minCellX; x <= maxCellX; x++) {
            for (int z = minCellZ; z <= maxCellZ; z++) {
                foreach (Entity target in dimension.EntityIndex.GetCellEntities(x, z)) {
                    if (ReferenceEquals(target, source) || target.Dead || target.GetTrait<ProjectileTrait>() is not null ||
                        target.GetTrait<EntityMovementTrait>() is not { } targetMovement)
                        continue;

                    Vector3 center = new(
                        target.Position.X,
                        target.Position.Y + target.GetCollisionHeight() * 0.5f,
                        target.Position.Z
                    );
                    Vector3 direction = center - origin;
                    float distance = direction.Length();
                    if (distance > radius) continue;
                    if (distance < 0.05f) direction = Vector3.UnitY;
                    else direction /= distance;

                    float strength = (1 - distance / radius) * 1.5f;
                    Vector3 motion = targetMovement.CombatMotion + direction * strength;
                    motion.Y += 0.25f;
                    targetMovement.ApplyCombatMotion(dimension, new SetActorMotionPacket {
                        TargetRuntimeId = target.RuntimeId,
                        Motion = new Vec3 { X = motion.X, Y = motion.Y, Z = motion.Z }
                    });
                }
            }
        }

        dimension.Broadcast(new LevelSoundEventPacket {
            SoundEvent = "wind_charge.burst",
            Position = source.Position,
            ActorIdentifier = source.Type?.Identifier ?? string.Empty,
            ActorUniqueId = unchecked((long)source.RuntimeId)
        }, source);
        dimension.Broadcast(new LevelEventPacket {
            EventId = (int)BasaltBE.Protocol.Enums.LevelEvent.ParticlesWindExplosion,
            Position = new Vec3 { X = origin.X, Y = origin.Y, Z = origin.Z }
        }, source);
    }

    private void Hatch(Dimension dimension) {
        if (Random.Shared.Next(8) != 0 || EntityPalette.Find("minecraft:chicken") is not { } chicken) return;
        int count = Random.Shared.Next(32) == 0 ? 4 : 1;
        for (int i = 0; i < count; i++) {
            Entity chick = new(chicken);
            chick.SetFlag(ActorFlag.Baby, true);
            chick.Position.X = Entity.Position.X;
            chick.Position.Y = Entity.Position.Y;
            chick.Position.Z = Entity.Position.Z;
            chick.Spawn(dimension);
        }
    }

    private void ProjectileSound(Dimension dimension, string sound) => dimension.Broadcast(new LevelSoundEventPacket {
        SoundEvent = sound,
        Position = Entity.Position,
        ActorIdentifier = Entity.Type?.Identifier ?? string.Empty,
        ActorUniqueId = unchecked((long)Entity.RuntimeId)
    }, Entity);

    private void FaceMotion(Vector3 velocity) {
        float scale = Math.Max(MathF.Abs(velocity.X), Math.Max(MathF.Abs(velocity.Y), MathF.Abs(velocity.Z)));
        if (scale == 0) return;

        float x = velocity.X / scale;
        float y = velocity.Y / scale;
        float z = velocity.Z / scale;
        float horizontal = MathF.Sqrt(x * x + z * z);

        bool arrowRotation = Entity.Type?.Identifier is "minecraft:arrow" or "minecraft:thrown_trident";
        float rotationScale = arrowRotation ? 180 / MathF.PI : -180 / MathF.PI;
        Entity.Rotation.X = MathF.Atan2(y, horizontal) * rotationScale;
        Entity.Rotation.Y = MathF.Atan2(x, z) * rotationScale;
        Entity.HeadRotation = Entity.Rotation.Y;
    }

    private void Remove() {
        if (Entity.SpawnedDimension is not { } dimension) return;
        dimension.Broadcast(new RemoveActorPacket { ActorId = Entity.UniqueId }, Entity);
        dimension.RemoveEntity(Entity);
    }
}
