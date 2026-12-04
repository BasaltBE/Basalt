using BasaltBE.Basalt.Profiling;
using System.Numerics;
using BasaltBE.Nbt.Types;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Basalt.Entities.Effects;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Entities.Types.Components;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Basalt.Worlds.Dimensions.Chunks;
using BasaltBE.Protocol.Types;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Entities.Traits;

[EntityTraitAppliesTo(
    Identifiers = ["minecraft:player", "minecraft:xp_orb", "minecraft:tnt"],
    Components = ["minecraft:movement", "minecraft:movement.basic", "minecraft:movement.generic"]
)]
public sealed class EntityMovementTrait(Entity entity) : EntityTrait(entity) {
    private const float CollisionEpsilon = 0.001f;
    private const float AiMovementScale = 0.7f;
    private const float AiJumpVelocity = 0.42f;
    private const float AiTurnDegreesPerTick = 30;
    internal const float PositionBroadcastThreshold = 0.01f;
    internal const float RotationBroadcastThreshold = 1;
    internal Vector3 BroadcastPosition;
    internal Vector2 BroadcastRotation;
    internal float BroadcastHeadRotation;
    internal bool BroadcastOnGround;
    internal bool ProjectileControlled;
    internal ulong KnockbackUntilTick;
    internal float AiMotionX;
    internal float AiMotionZ;
    internal bool AiJump;
    public readonly Vec3 Motion = new();
    internal Vector3 PlayerCombatMotion;
    public float Gravity = 0.08f;
    public float Drag = 0.02f;
    public bool VerticalDragBeforeGravity;
    public float TerminalVelocity = -3.92f;
    public float MovementSpeed = 0.1f;
    internal float EffectiveMovementSpeed {
        get {
            float speed = Entity.Attributes.Get("minecraft:movement") is { Default: > 0 } attribute
                ? MovementSpeed * attribute.Current / attribute.Default
                : MovementSpeed;
            return speed * (Entity.GetTrait<EntityHealthTrait>()?.FreezeMovementMultiplier ?? 1);
        }
    }
    public const float KnockbackHorizontal = 0.4f;
    public const float KnockbackVertical = 0.4f;
    public const float KnockbackVerticalLimit = 0.4f;
    public const float ExtraKnockbackHorizontal = 0.5f;
    public const float ExtraKnockbackVertical = 0.1f;
    internal bool Grounded;
    bool smallEntity;
    Chunk? restingChunk;
    long restingChunkRevision;
    Vector3 restingPosition;
    float restingWidth;
    float restingHeight;
    public bool Jumping;
    public bool HorizontalCollision;
    public bool VerticalCollision;
    public ulong? InputTick;

    public override void Read(CompoundTag tag) {
        if (Entity is Player) return;
        Grounded = tag.Get<ByteTag>("OnGround") is { Value: not 0 };
        VerticalCollision = Grounded;
        restingChunk = null;
    }

    public override void Write(CompoundTag tag) {
        if (Entity is not Player) tag.Add("OnGround", new ByteTag { Value = Grounded ? (byte)1 : (byte)0 });
    }

    public override void OnSpawn() {
        if (Entity is not Player && !ProjectileControlled) Entity.SetFlag(ActorFlag.HasGravity, true);
        AiMotionX = 0;
        AiMotionZ = 0;
        AiJump = false;
        restingChunk = null;
        BroadcastPosition = new Vector3(Entity.Position.X, Entity.Position.Y, Entity.Position.Z);
        BroadcastRotation = new Vector2(Entity.Rotation.X, Entity.Rotation.Y);
        BroadcastHeadRotation = Entity.HeadRotation;
        BroadcastOnGround = VerticalCollision && Motion.Y <= 0;
    }

    public override void OnRespawn() {
        Motion.X = 0;
        Motion.Y = 0;
        Motion.Z = 0;
        AiMotionX = 0;
        AiMotionZ = 0;
        AiJump = false;
        Grounded = false;
        restingChunk = null;
        Jumping = false;
        HorizontalCollision = false;
        VerticalCollision = false;
        BroadcastPosition = new Vector3(Entity.Position.X, Entity.Position.Y, Entity.Position.Z);
        BroadcastRotation = new Vector2(Entity.Rotation.X, Entity.Rotation.Y);
        BroadcastHeadRotation = Entity.HeadRotation;
        BroadcastOnGround = false;
    }

    public override void OnAdd() {
        smallEntity = Entity is ItemEntity || Entity.GetTrait<ExperienceOrbTrait>() is not null;
        if (Entity.Type?.PropertiesPayload?.Components.Movement is { } movement) {
            EntityNumericValue? value = movement.Value;
            double? speed = value?.Value ?? value?.Range?.RangeMax;
            if (speed is double configuredSpeed && double.IsFinite(configuredSpeed) &&
                configuredSpeed >= 0 && configuredSpeed <= float.MaxValue)
                MovementSpeed = (float)configuredSpeed;
        } else if (Entity.Type?.Identifier == "minecraft:villager_v2") MovementSpeed = 0.5f;

        float maximum = Entity.Type?.PropertiesPayload?.Components.Movement?.Max is double max &&
            double.IsFinite(max) && max >= MovementSpeed && max <= float.MaxValue
                ? (float)max
                : Math.Max(MovementSpeed, 1f);
        Entity.Attributes.Set(
            "minecraft:movement",
            0,
            maximum,
            MovementSpeed,
            0,
            maximum,
            MovementSpeed
        );
    }

    internal void FaceAiMovement() {
        float targetYaw = MathF.Atan2(-AiMotionX, AiMotionZ) * (180 / MathF.PI);
        float turn = MathF.IEEERemainder(targetYaw - Entity.Rotation.Y, 360);
        float yaw = Entity.Rotation.Y + Math.Clamp(turn, -AiTurnDegreesPerTick, AiTurnDegreesPerTick);
        Entity.Rotation.Y = MathF.IEEERemainder(yaw, 360);
        Entity.HeadRotation = Entity.Rotation.Y;
    }

    public override void Tick() {
        using ProfilerZone profile = Profiler.Zone("EntityMovement.Tick");
        if (Entity is Player || ProjectileControlled || Entity.Dead || Entity.Flags.Get(ActorFlag.Riding) ||
            Entity.SpawnedDimension is not Dimension dimension)
            return;

        bool noAi = Entity.Flags.Get(ActorFlag.NoAi);
        float aiMotionX = noAi ? 0 : AiMotionX;
        float aiMotionZ = noAi ? 0 : AiMotionZ;
        AiMotionX = 0;
        AiMotionZ = 0;
        if (Entity.SimulationAge < KnockbackUntilTick) aiMotionX = aiMotionZ = 0;

        FluidContact fluid = Entity.GetFluidContact();
        bool water = fluid.WaterDepth > 0;
        bool lava = !water && fluid.LavaDepth > 0;
        bool aiJump = !noAi && AiJump && Grounded && !water && !lava;
        AiJump = false;
        bool gravity = Entity.Flags.Get(ActorFlag.HasGravity);

        EntityEffectTrait? effects = Entity.GetTrait<EntityEffectTrait>();
        int? levitation = !water && !lava ? effects?.GetAmplifier(EffectPalette.Levitation) : null;

        bool stationary = Motion.X == 0 && Motion.Y == 0 && Motion.Z == 0 &&
            aiMotionX == 0 && aiMotionZ == 0 && !aiJump && !water && !lava && levitation is null;
        if (!gravity && stationary) return;

        float width = Entity.CollisionWidth;
        float height = Entity.GetCollisionHeight();
        if (Grounded && stationary && gravity && Gravity > 0 &&
            restingChunk is { } cached &&
            restingPosition.X == Entity.Position.X &&
            restingPosition.Y == Entity.Position.Y &&
            restingPosition.Z == Entity.Position.Z &&
            restingWidth == width &&
            restingHeight == height &&
            cached.Revision == restingChunkRevision &&
            dimension.GetChunk(cached.X, cached.Z) == cached) {
            HorizontalCollision = false;
            VerticalCollision = true;
            return;
        }

        bool living = !smallEntity && (Entity.Type?.PropertiesPayload?.Components.Health is not null ||
            Entity.GetTrait<EntityHealthTrait>() is not null);
        float drag = Math.Clamp(Drag, 0, 1);
        float verticalDrag = 1 - drag;
        float horizontalDrag = verticalDrag;
        if (Grounded && !water && !lava) {
            int blockX = (int)MathF.Floor(Entity.Position.X);
            int blockY = (int)MathF.Floor(Entity.Position.Y - CollisionEpsilon);
            int blockZ = (int)MathF.Floor(Entity.Position.Z);
            horizontalDrag *= dimension.GetPermutation(blockX, blockY, blockZ).GetSurfaceFriction();
        }

        Vector3 velocity = new(Motion.X, Motion.Y, Motion.Z);
        if (water || lava) {
            Vector3 current = water ? fluid.WaterFlow : fluid.LavaFlow;
            if (!smallEntity && current.LengthSquared() > 0) current = Vector3.Normalize(current);
            float acceleration = water ? 0.014f : dimension.Type == DimensionType.Nether ? 0.007f : 0.0023333334f;
            float depth = water ? fluid.WaterDepth : fluid.LavaDepth;
            velocity += current * (acceleration * Math.Min(1, depth / 0.4f));
        }
        if (smallEntity && (water || lava)) {
            float fluidDrag = (water ? 0.99f : 0.95f) * verticalDrag;
            velocity.X *= fluidDrag;
            velocity.Z *= fluidDrag;
            if (gravity) {
                if ((water ? fluid.WaterDepth : fluid.LavaDepth) <= 0.1f) velocity.Y = -0.02f;
                else if (velocity.Y < 0.06f) velocity.Y += 0.0005f;
            }
            velocity.Y *= verticalDrag;
        } else if ((water || lava) && living) {
            float slowdown = water ? 0.8f : 0.5f;
            velocity *= slowdown;
            if (gravity) velocity.Y -= 0.02f;
            if (Jumping) velocity.Y += 0.04f;
        } else {
            velocity.X *= horizontalDrag;
            velocity.Z *= horizontalDrag;
            if (levitation is int amplifier) {
                velocity.Y += (0.05f * (amplifier + 1) - velocity.Y) * 0.2f;
                velocity.Y *= verticalDrag;
            } else if (gravity) {
                float acceleration = Math.Max(0, Gravity);
                if (velocity.Y <= 0 && effects?.GetAmplifier(EffectPalette.SlowFalling) is not null)
                    acceleration = Math.Min(acceleration, 0.01f);

                velocity.Y = VerticalDragBeforeGravity
                    ? velocity.Y * verticalDrag - acceleration
                    : (velocity.Y - acceleration) * verticalDrag;
                velocity.Y = Math.Max(velocity.Y, TerminalVelocity);
            } else if (VerticalDragBeforeGravity) {
                velocity.Y *= verticalDrag;
            }
        }

        if (aiJump) {
            int jumpBoostLevel = (effects?.GetAmplifier(EffectPalette.JumpBoost) ?? -1) + 1;
            velocity.Y = MathF.Max(velocity.Y, AiJumpVelocity + 0.1f * jumpBoostLevel);
        }

        Vector3 requested = velocity;
        requested.X += aiMotionX * AiMovementScale;
        requested.Z += aiMotionZ * AiMovementScale;

        if (living && (requested.X != 0 || requested.Y != 0 || requested.Z != 0) &&
            dimension.GetPermutation((int)MathF.Floor(Entity.Position.X), (int)MathF.Floor(Entity.Position.Y),
                (int)MathF.Floor(Entity.Position.Z)).Identifier == "minecraft:web") {
            float speed = effects?.GetAmplifier(EffectPalette.Weaving) is not null ? 0.5f : 0.25f;
            requested *= speed;
        }

        Vector3 position = new(Entity.Position.X, Entity.Position.Y, Entity.Position.Z);
        Vector3 moved = ClipMotion(dimension, position, requested, width, height);
        if (living && !aiJump && (Grounded || requested.Y < 0 && moved.Y != requested.Y) &&
            (moved.X != requested.X || moved.Z != requested.Z)) {
            Vector3 up = ClipMotion(dimension, position, new Vector3(0, 0.6f, 0), width, height);
            Vector3 across = ClipMotion(dimension, position + up, new Vector3(requested.X, 0, requested.Z), width, height);
            Vector3 down = ClipMotion(dimension, position + up + across, new Vector3(0, requested.Y - up.Y, 0), width, height);
            if (across.X * across.X + across.Z * across.Z > moved.X * moved.X + moved.Z * moved.Z) moved = up + across + down;
        }

        HorizontalCollision = moved.X != requested.X || moved.Z != requested.Z;
        VerticalCollision = moved.Y != requested.Y;
        Grounded = VerticalCollision && requested.Y < 0;
        Motion.X = moved.X != requested.X || MathF.Abs(velocity.X) < 0.003f && !water && !lava ? 0 : velocity.X;
        Motion.Y = VerticalCollision ? 0 : velocity.Y;
        Motion.Z = moved.Z != requested.Z || MathF.Abs(velocity.Z) < 0.003f && !water && !lava ? 0 : velocity.Z;

        if (moved != Vector3.Zero) {
            Entity.Position.X += moved.X;
            Entity.Position.Y += moved.Y;
            Entity.Position.Z += moved.Z;
            restingChunk = null;
            Entity.OnMove();
        } else if (Grounded && gravity && Gravity > 0 &&
            Motion.X == 0 && Motion.Y == 0 && Motion.Z == 0 && !water && !lava) {
            float halfWidth = width * 0.5f;

            int minChunkX = (int)MathF.Floor(position.X - halfWidth + CollisionEpsilon) >> 4;
            int maxChunkX = (int)MathF.Floor(position.X + halfWidth - CollisionEpsilon) >> 4;
            int minChunkZ = (int)MathF.Floor(position.Z - halfWidth + CollisionEpsilon) >> 4;
            int maxChunkZ = (int)MathF.Floor(position.Z + halfWidth - CollisionEpsilon) >> 4;

            if (minChunkX == maxChunkX && minChunkZ == maxChunkZ &&
                dimension.GetChunk(minChunkX, minChunkZ) is { } chunk) {
                restingChunk = chunk;
                restingChunkRevision = chunk.Revision;
                restingPosition = position;
                restingWidth = width;
                restingHeight = height;
            } else {
                restingChunk = null;
            }
        } else {
            restingChunk = null;
        }
    }

    static Vector3 ClipMotion(Dimension dimension, Vector3 position, Vector3 motion, float width, float height) {
        using ProfilerZone profile = Profiler.Zone("EntityMovement.ClipMotion");
        Vector3 minimum = new(position.X - width * 0.5f, position.Y, position.Z - width * 0.5f);
        Vector3 maximum = new(position.X + width * 0.5f, position.Y + height, position.Z + width * 0.5f);
        BlockPermutation? previous = null;
        BlockCollisionBox[] previousBoxes = [];
        Chunk? cachedChunk = null;
        int cachedChunkX = int.MinValue;
        int cachedChunkZ = int.MinValue;
        for (int pass = 0; pass < 3; pass++) {
            int axis = pass == 0 ? 1 : pass == 1 ? 0 : 2;
            float delta = motion[axis];
            if (delta == 0) continue;

            Vector3 sweptMinimum = minimum;
            Vector3 sweptMaximum = maximum;
            sweptMinimum[axis] += Math.Min(0, delta);
            sweptMaximum[axis] += Math.Max(0, delta);
            int minX = (int)MathF.Floor(sweptMinimum.X + CollisionEpsilon);
            int maxX = (int)MathF.Floor(sweptMaximum.X - CollisionEpsilon);
            int minY = Math.Max(dimension.MinimumY, (int)MathF.Floor(sweptMinimum.Y - 0.5f + CollisionEpsilon));
            int maxY = Math.Min(dimension.MaximumY, (int)MathF.Floor(sweptMaximum.Y - CollisionEpsilon));
            int minZ = (int)MathF.Floor(sweptMinimum.Z + CollisionEpsilon);
            int maxZ = (int)MathF.Floor(sweptMaximum.Z - CollisionEpsilon);
            for (int x = minX; x <= maxX && delta != 0; x++) {
                int chunkX = x >> 4;
                int localX = x & 15;
                for (int z = minZ; z <= maxZ && delta != 0; z++) {
                    int chunkZ = z >> 4;
                    if (chunkX != cachedChunkX || chunkZ != cachedChunkZ) {
                        cachedChunk = dimension.GetChunk(chunkX, chunkZ);
                        cachedChunkX = chunkX;
                        cachedChunkZ = chunkZ;
                    }
                    Chunk? chunk = cachedChunk;
                    int localZ = z & 15;
                    int column = BlockStorage.GetIndex(localX, 0, localZ);
                    SubChunk? section = null;
                    int sectionY = int.MinValue;
                    for (int y = minY; y <= maxY && delta != 0; y++) {
                        BlockCollisionBox[] boxes;
                        if (chunk is not null) {
                            int subY = y >> 4;
                            if (subY != sectionY) {
                                sectionY = subY;
                                section = chunk.GetSubChunk(subY);
                            }
                            if (section is null || section.Empty) {
                                y = (subY << 4) + 15;
                                continue;
                            }
                            BlockPermutation permutation = section.GetPermutationAt(column + (y & 15));
                            if (permutation != previous) {
                                previous = permutation;
                                previousBoxes = permutation.GetCollisionInfo().Boxes;
                            }
                            boxes = previousBoxes;
                            if (boxes.Length == 0) continue;
                        } else {
                            boxes = CachedCollision.FullCubeBoxes;
                        }

                        for (int boxIndex = 0; boxIndex < boxes.Length; boxIndex++) {
                            BlockCollisionBox box = boxes[boxIndex];
                            if (axis == 1) {
                                if (maximum.X <= x + box.MinX + CollisionEpsilon || minimum.X >= x + box.MaxX - CollisionEpsilon ||
                                    maximum.Z <= z + box.MinZ + CollisionEpsilon || minimum.Z >= z + box.MaxZ - CollisionEpsilon)
                                    continue;
                                if (delta > 0 && maximum.Y <= y + box.MinY + CollisionEpsilon)
                                    delta = Math.Min(delta, Math.Max(0, y + box.MinY - maximum.Y));
                                else if (delta < 0 && minimum.Y >= y + box.MaxY - CollisionEpsilon)
                                    delta = Math.Max(delta, Math.Min(0, y + box.MaxY - minimum.Y));
                            } else if (axis == 0) {
                                if (maximum.Y <= y + box.MinY + CollisionEpsilon || minimum.Y >= y + box.MaxY - CollisionEpsilon ||
                                    maximum.Z <= z + box.MinZ + CollisionEpsilon || minimum.Z >= z + box.MaxZ - CollisionEpsilon)
                                    continue;
                                if (delta > 0 && maximum.X <= x + box.MinX + CollisionEpsilon)
                                    delta = Math.Min(delta, Math.Max(0, x + box.MinX - maximum.X));
                                else if (delta < 0 && minimum.X >= x + box.MaxX - CollisionEpsilon)
                                    delta = Math.Max(delta, Math.Min(0, x + box.MaxX - minimum.X));
                            } else {
                                if (maximum.X <= x + box.MinX + CollisionEpsilon || minimum.X >= x + box.MaxX - CollisionEpsilon ||
                                    maximum.Y <= y + box.MinY + CollisionEpsilon || minimum.Y >= y + box.MaxY - CollisionEpsilon)
                                    continue;
                                if (delta > 0 && maximum.Z <= z + box.MinZ + CollisionEpsilon)
                                    delta = Math.Min(delta, Math.Max(0, z + box.MinZ - maximum.Z));
                                else if (delta < 0 && minimum.Z >= z + box.MaxZ - CollisionEpsilon)
                                    delta = Math.Max(delta, Math.Min(0, z + box.MaxZ - minimum.Z));
                            }
                        }
                    }
                }
            }
            minimum[axis] += delta;
            maximum[axis] += delta;
            motion[axis] = delta;
        }

        return motion;
    }

    internal bool CalculateKnockback(Entity source, Vec3 velocity, Vector3? direction = null, int extraKnockback = 0) {
        using ProfilerZone profile = Profiler.Zone("EntityMovement.CalculateKnockback");
        double x = direction?.X ?? ((double)Entity.Position.X - source.Position.X);
        double z = direction?.Z ?? ((double)Entity.Position.Z - source.Position.Z);
        double length = Math.Sqrt(x * x + z * z);
        if (length == 0 && extraKnockback <= 0) return false;

        float resistance = Math.Clamp(Entity.Attributes.Get("minecraft:knockback_resistance")?.Current ?? 0, 0, 1);
        if (resistance > 0 && Random.Shared.NextDouble() <= resistance) return false;

        Vector3 previous = CombatMotion;
        if (length > 0) {
            double scale = KnockbackHorizontal / length;
            velocity.X = (float)(previous.X * 0.5 + x * scale);
            velocity.Y = MathF.Min(previous.Y * 0.5f + KnockbackVertical, KnockbackVerticalLimit);
            velocity.Z = (float)(previous.Z * 0.5 + z * scale);
        } else {
            velocity.X = previous.X;
            velocity.Y = previous.Y;
            velocity.Z = previous.Z;
        }

        if (extraKnockback > 0) {
            float extraX;
            float extraZ;
            if (float.IsFinite(source.Rotation.Y)) {
                float yaw = source.Rotation.Y * (MathF.PI / 180);
                extraX = -MathF.Sin(yaw);
                extraZ = MathF.Cos(yaw);
            } else if (length > 0) {
                extraX = (float)(x / length);
                extraZ = (float)(z / length);
            } else {
                extraX = 0;
                extraZ = 0;
            }

            float horizontal = extraKnockback * ExtraKnockbackHorizontal;
            velocity.X += extraX * horizontal;
            velocity.Y += ExtraKnockbackVertical;
            velocity.Z += extraZ * horizontal;
        }

        return true;
    }

    internal Vector3 CombatMotion => Entity is Player ? PlayerCombatMotion : new(Motion.X, Motion.Y, Motion.Z);

    internal void ApplyCombatMotion(Dimension dimension, SetActorMotionPacket packet) {
        if (Entity is Player player) {
            Vec3 motion = packet.Motion;
            PlayerCombatMotion = new(motion.X, motion.Y, motion.Z);
            dimension.Broadcast(packet, Entity, exclude: player);
            player.SendPacket(packet);
        } else {
            Motion.X = packet.Motion.X;
            Motion.Y = packet.Motion.Y;
            Motion.Z = packet.Motion.Z;
            dimension.Broadcast(packet, Entity);
        }
    }
}
