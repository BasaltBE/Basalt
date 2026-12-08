using BasaltBE.Basalt.Blocks.Traits;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Enchantments.Vanilla;
using BasaltBE.Basalt.LootTables;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Entities.Traits;

internal sealed class FishingHookTrait(Entity entity, Player owner, ItemStack rod, HandSlot hand, EntityMovementTrait movement)
    : EntityTrait(entity) {
    private readonly int lureTicks = LureEnchantment.OnCast(rod);
    internal ItemStack Rod => rod;
    private int waitTicks;
    private int approachTicks;
    private int biteTicks;
    private float approachAngle;

    internal bool Active(PlayerInventoryTrait inventory) {
        float dx = Entity.Position.X - owner.Position.X;
        float dy = Entity.Position.Y - owner.Position.Y;
        float dz = Entity.Position.Z - owner.Position.Z;
        return Entity.SpawnedDimension == owner.Dimension && !owner.Dead && !owner.Disposed &&
            ReferenceEquals(inventory.GetHeldItem(hand), rod) && rod.StackSize > 0 &&
            dx * dx + dy * dy + dz * dz <= 1024;
    }

    internal ActorDataItem CreateOwnerData() => new() {
        Id = (uint)ActorDataId.Owner,
        Type = DataItemType.Int64,
        Value = owner.UniqueId
    };

    public override void Tick() {
        if (Entity.SpawnedDimension is not { } dimension) return;

        int x = (int)MathF.Floor(Entity.Position.X);
        int y = (int)MathF.Floor(Entity.Position.Y);
        int z = (int)MathF.Floor(Entity.Position.Z);
        if (dimension.GetLoadedPermutation(x, y, z) is not { Identifier: "minecraft:water" or "minecraft:flowing_water" } water) {
            if (movement.ProjectileControlled) {
                movement.ProjectileControlled = false;
                Entity.SetFlag(ActorFlag.HasGravity, true);
                waitTicks = approachTicks = biteTicks = 0;
            }
            return;
        }

        if (!movement.ProjectileControlled) {
            movement.ProjectileControlled = true;
            Entity.SetFlag(ActorFlag.HasGravity, false);
            movement.Motion.X = movement.Motion.Y = movement.Motion.Z = 0;
        }

        if (biteTicks > 0) biteTicks--;
        else if (approachTicks > 0) {
            if (--approachTicks == 0) {
                biteTicks = Random.Shared.Next(20, 41);
                dimension.Broadcast(new ActorEventPacket {
                    TargetRuntimeId = Entity.RuntimeId,
                    Event = ActorEvent.FishhookHooktime
                }, Entity);
                dimension.Broadcast(new LevelSoundEventPacket {
                    Position = Entity.Position,
                    SoundEvent = "random.splash"
                }, Entity);
            } else if (approachTicks % 2 == 0) {
                approachAngle += (Random.Shared.NextSingle() - Random.Shared.NextSingle()) * 0.16f;
                (float sin, float cos) = MathF.SinCos(approachAngle);
                float distance = approachTicks * 0.1f;
                float trailX = Entity.Position.X + sin * distance;
                float trailZ = Entity.Position.Z + cos * distance;
                if (dimension.GetLoadedPermutation((int)MathF.Floor(trailX), y, (int)MathF.Floor(trailZ)) is {
                    Identifier: "minecraft:water" or "minecraft:flowing_water"
                } trailWater) {
                    float trailY = y + FluidTrait.SurfaceHeight(trailWater);
                    dimension.Broadcast(new LevelEventPacket {
                        EventId = (int)LevelEvent.ParticleWaterWake,
                        Position = new Vec3 { X = trailX, Y = trailY, Z = trailZ }
                    }, Entity);
                    if (Random.Shared.NextSingle() < 0.15f)
                        dimension.Broadcast(new LevelEventPacket {
                            EventId = (int)LevelEvent.ParticleBubble,
                            Position = new Vec3 { X = trailX, Y = trailY - 0.1f, Z = trailZ }
                        }, Entity);
                }
            }
        } else if (waitTicks == 0) {
            waitTicks = Math.Max(0, Random.Shared.Next(100, 601) - lureTicks);
        } else if (--waitTicks == 0) {
            approachTicks = Random.Shared.Next(20, 81);
            approachAngle = Random.Shared.NextSingle() * MathF.Tau;
        }

        float height = Math.Max(0.02f, FluidTrait.SurfaceHeight(water) - (biteTicks > 0 ? 0.18f : 0.04f));
        float surface = y + height;
        if (surface == Entity.Position.Y) return;

        Entity.Position.Y = surface;
        Entity.OnMove();
    }

    internal int ReelIn() {
        if (Entity.SpawnedDimension is not { } dimension) return 0;

        int wear = movement.Grounded && !movement.ProjectileControlled ? 2 : 0;
        Entity.Despawn();
        if (biteTicks > 0) {
            ItemEntity catchItem = new(FishingLoot.Roll(LuckOfTheSeaEnchantment.OnCatch(rod))) {
                FromFishing = true,
                MovementUpdateInterval = 1
            };
            catchItem.Position.X = Entity.Position.X;
            catchItem.Position.Y = Entity.Position.Y;
            catchItem.Position.Z = Entity.Position.Z;
            if (catchItem.GetTrait<EntityMovementTrait>() is { } motion) {
                float dx = owner.Position.X - Entity.Position.X;
                float dy = owner.Position.Y + owner.HeadOffset - Entity.Position.Y;
                float dz = owner.Position.Z - Entity.Position.Z;
                motion.Motion.X = dx * 0.1f;
                motion.Motion.Y = dy * 0.1f + MathF.Sqrt(MathF.Sqrt(dx * dx + dy * dy + dz * dz)) * 0.08f;
                motion.Motion.Z = dz * 0.1f;
            }
            catchItem.Spawn(dimension);
            owner.Network.Server.ExperienceDrops.Drop(dimension, owner.Position, Random.Shared.Next(1, 7));
            wear = 1;
        }

        return wear;
    }
}
