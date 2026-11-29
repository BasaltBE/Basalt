using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.AI;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;
using BasaltBE.Nbt.Types;

namespace BasaltBE.Basalt.Entities.Traits;

[EntityTraitAppliesTo(Identifiers = ["minecraft:chicken", "minecraft:pig", "minecraft:cow", "minecraft:sheep"])]
public sealed class FarmAnimalTrait(Entity entity) : EntityTrait(entity) {
    private const ulong EggInterval = 6000;
    private const ulong EggVariance = 6000;
    private const ulong LoveDuration = 600;
    private const ulong LoveHeartInterval = 10;
    private const ulong CourtshipDuration = 60;
    private const int BabyDuration = 24000;
    private const int BreedCooldown = 6000;
    private const float MateRangeSquared = 256;
    private const float MateStopDistanceSquared = 2.25f;
    private static readonly string[] ChickenFoods = [
        "minecraft:wheat_seeds", "minecraft:beetroot_seeds", "minecraft:melon_seeds", "minecraft:pumpkin_seeds",
        "minecraft:pitcher_pod", "minecraft:torchflower_seeds"
    ];
    private static readonly string[] PigFoods = ["minecraft:carrot", "minecraft:potato", "minecraft:beetroot"];
    private static readonly string[] CowFoods = ["minecraft:wheat"];
    private static readonly string[] SheepFoods = ["minecraft:wheat"];
    private static readonly ItemType Egg = ItemPalette.Find("minecraft:egg")!;
    private static readonly ItemType Wool = ItemPalette.Find("minecraft:white_wool")!;
    private int age;
    private ulong loveUntil;
    private ulong nextLoveHeartTick;
    private ulong nextMateSearch;
    private ulong nextEggTick;
    private ulong layingEggUntil;
    private ulong breedAt;
    private Entity? mate;
    private EntityGoalState mateState;

    public override void OnSpawn() {
        if (Entity.Flags.Get(ActorFlag.Baby) && age == 0) age = -BabyDuration;
        if (Entity.Type?.Identifier == "minecraft:chicken" && nextEggTick == 0)
            nextEggTick = Entity.SimulationAge + EggInterval + (ulong)Random.Shared.NextInt64((long)EggVariance + 1);
    }

    public override void OnItemUsedOnEntity(Entity user, ItemStack? item, Vec3 hitPosition) {
        if (user is not Player player || item is null ||
            player.GetTrait<PlayerInventoryTrait>() is not { } inventory ||
            !ReferenceEquals(inventory.Inventory.GetItem(inventory.SelectedSlot), item) ||
            Entity.Dead ||
            Entity.SpawnedDimension is not { } dimension ||
            player.Dimension != dimension)
            return;

        string? animal = Entity.Type?.Identifier;
        if (animal == "minecraft:cow" && item.Type.Identifier == "minecraft:bucket" &&
            !Entity.Flags.Get(ActorFlag.Baby)) {
            ItemStack milk = new("minecraft:milk_bucket");
            if (player.Abilities.Get(PlayerAbility.InstantBuild)) {
                if (!inventory.Inventory.CanAddItem(milk)) return;
                inventory.Inventory.AddItem(milk);
            } else if (item.StackSize == 1)
                inventory.Inventory.SetItem(inventory.SelectedSlot, milk);
            else {
                if (!inventory.Inventory.CanAddItem(milk)) return;
                inventory.Inventory.ConsumeItem(inventory.SelectedSlot, 1);
                inventory.Inventory.AddItem(milk);
            }
            PlaySound(dimension, "milk", Entity);
            return;
        }

        if (animal == "minecraft:sheep" && item.Type.Identifier == "minecraft:shears" &&
            !Entity.Flags.Get(ActorFlag.Baby) && !Entity.Flags.Get(ActorFlag.Sheared)) {
            Entity.SetFlag(ActorFlag.Sheared, true);
            if (!player.Abilities.Get(PlayerAbility.InstantBuild)) item.DamageDurability(1);
            dimension.Broadcast(new LevelSoundEventPacket {
                SoundEvent = "mob.sheep.shear",
                Position = new Vec3 { X = Entity.Position.X, Y = Entity.Position.Y, Z = Entity.Position.Z },
                ActorIdentifier = "minecraft:sheep",
                ActorUniqueId = unchecked((long)Entity.RuntimeId)
            }, Entity);
            new ItemEntity(new ItemStack(Wool, (ushort)Random.Shared.Next(1, 4)), Entity).Spawn(dimension);
            return;
        }

        if (Entity.Flags.Get(ActorFlag.Baby) || age != 0 || loveUntil > Entity.SimulationAge ||
            !IsBreedingFood(animal, item.Type.Identifier)) return;

        loveUntil = Entity.SimulationAge + LoveDuration;
        nextLoveHeartTick = Entity.SimulationAge + LoveHeartInterval;
        nextMateSearch = Entity.SimulationAge;
        Entity.SetFlag(ActorFlag.InLove, true);
        dimension.Broadcast(new ActorEventPacket { TargetRuntimeId = Entity.RuntimeId, Event = ActorEvent.LoveHearts }, Entity);
        if (!player.Abilities.Get(PlayerAbility.InstantBuild)) inventory.Inventory.ConsumeItem(inventory.SelectedSlot, 1);
    }

    public override void Tick() {
        if (Entity.SpawnedDimension is not { } dimension) return;
        ulong tick = Entity.SimulationAge;
        if (age < 0) {
            age++;
            if (age == 0) {
                Entity.SetFlag(ActorFlag.Baby, false);
                dimension.Broadcast(new ActorEventPacket { TargetRuntimeId = Entity.RuntimeId, Event = ActorEvent.ActorGrowUp }, Entity);
            }
        } else if (age > 0) age--;

        if (Entity.Flags.Get(ActorFlag.InLove) && tick >= loveUntil) Entity.SetFlag(ActorFlag.InLove, false);
        else if (Entity.Flags.Get(ActorFlag.InLove) && tick >= nextLoveHeartTick) {
            nextLoveHeartTick = tick + LoveHeartInterval;
            dimension.Broadcast(new ActorEventPacket { TargetRuntimeId = Entity.RuntimeId, Event = ActorEvent.LoveHearts }, Entity);
        }
        bool courting = Entity.Flags.Get(ActorFlag.InLove) && !Entity.Flags.Get(ActorFlag.NoAi) &&
            Entity.GetTrait<RideableTrait>() is not { RiderCount: > 0 };
        if (courting) {
            if (tick >= nextMateSearch) {
                nextMateSearch = tick + 5;
                Entity? candidate = FindMate(dimension, tick);
                if (candidate != mate) {
                    if (mate?.GetTrait<FarmAnimalTrait>() is { } oldPartner && oldPartner.mate == Entity) {
                        oldPartner.mate = null;
                        oldPartner.breedAt = 0;
                        oldPartner.mateState = default;
                    }
                    mate = candidate;
                    breedAt = 0;
                    mateState = default;
                    if (mate?.GetTrait<FarmAnimalTrait>() is { } partner) partner.mate = Entity;
                }
            }

            if (mate is { Dead: false } target && target.SpawnedDimension == dimension && !target.Flags.Get(ActorFlag.NoAi) &&
                target.GetTrait<FarmAnimalTrait>() is { } mateTrait && mateTrait.mate == Entity) {
                EntityMovementTrait? movement = Entity.GetTrait<EntityMovementTrait>();
                float dx = target.Position.X - Entity.Position.X;
                float dy = target.Position.Y - Entity.Position.Y;
                float dz = target.Position.Z - Entity.Position.Z;
                if (dx * dx + dy * dy + dz * dz <= MateStopDistanceSquared && MathF.Abs(dy) < 1.8f) {
                    if (movement is not null) {
                        movement.AiMotionX = 0;
                        movement.AiMotionZ = 0;
                    }
                    mateState.PathLength = 0;
                    if (Entity.UniqueId < target.UniqueId) {
                        if (breedAt == 0) breedAt = tick + CourtshipDuration;
                        else if (tick >= breedAt) Breed(dimension, target);
                    }
                } else {
                    breedAt = 0;
                    if (movement is not null) {
                        movement.AiMotionX = 0;
                        movement.AiMotionZ = 0;
                        if (movement.HorizontalCollision || tick >= mateState.PathTick + 10 || mateState.Path is null ||
                            mateState.PathLength > 0 && mateState.PathIndex >= mateState.PathLength) {
                            EntityPathfinder.FindPath(Entity, dimension, target.Position.X, target.Position.Y, target.Position.Z,
                                MateStopDistanceSquared, ref mateState, false);
                            mateState.PathIndex = 0;
                            mateState.PathTick = tick;
                        }

                        float speed = Entity.Type?.Identifier == "minecraft:chicken" ? 0.35f : 0.25f;
                        int x = (int)MathF.Floor(Entity.Position.X);
                        int y = (int)MathF.Floor(Entity.Position.Y);
                        int z = (int)MathF.Floor(Entity.Position.Z);
                        while (mateState.Path is { } path && mateState.PathIndex < mateState.PathLength) {
                            float waypointX = path[mateState.PathIndex].X + 0.5f - Entity.Position.X;
                            float waypointZ = path[mateState.PathIndex].Z + 0.5f - Entity.Position.Z;
                            if (waypointX * waypointX + waypointZ * waypointZ >= 0.16f) break;
                            mateState.PathIndex++;
                        }
                        (int X, int Y, int Z) next = mateState.Path is { } route && mateState.PathIndex < mateState.PathLength
                            ? route[mateState.PathIndex]
                            : (x, y, z);
                        float moveX = next.X + 0.5f - Entity.Position.X;
                        float moveZ = next.Z + 0.5f - Entity.Position.Z;
                        float lengthSquared = moveX * moveX + moveZ * moveZ;
                        if (lengthSquared > 0.04f) {
                            float scale = speed / MathF.Sqrt(lengthSquared);
                            movement.AiMotionX = moveX * scale;
                            movement.AiMotionZ = moveZ * scale;
                            Entity.Rotation.Y = MathF.Atan2(-moveX, moveZ) * (180 / MathF.PI);
                            Entity.HeadRotation = Entity.Rotation.Y;
                        }
                        if (next.Y > y && movement.Grounded) movement.AiJump = true;
                    }
                }
            }
        }

        if (!courting && mate is { } exMate) {
            if (exMate.GetTrait<FarmAnimalTrait>() is { } exPartner && exPartner.mate == Entity) {
                exPartner.mate = null;
                exPartner.breedAt = 0;
                exPartner.mateState = default;
            }
            mate = null;
            breedAt = 0;
            mateState = default;
        }

        if (Entity.Type?.Identifier != "minecraft:chicken" || Entity.Flags.Get(ActorFlag.Baby)) return;
        if (layingEggUntil != 0 && tick >= layingEggUntil) {
            Entity.SetFlag(ActorFlag.LayingEgg, false);
            layingEggUntil = 0;
        }
        if (tick < nextEggTick) return;

        Entity.SetFlag(ActorFlag.LayingEgg, true);
        layingEggUntil = tick + 20;
        nextEggTick = tick + EggInterval + (ulong)Random.Shared.NextInt64((long)EggVariance + 1);
        new ItemEntity(new ItemStack(Egg), Entity).Spawn(dimension);
        PlaySound(dimension, "mob.chicken.plop", Entity);
    }

    public override void Read(CompoundTag entityTag) {
        if (entityTag.Get<IntTag>("Age") is { } storedAge) age = storedAge.Value;
        if (entityTag.Get<IntTag>("EggLayTime") is { Value: > 0 } eggTime)
            nextEggTick = Entity.SimulationAge + (ulong)eggTime.Value;
    }

    public override void Write(CompoundTag entityTag) {
        entityTag.Add("Age", new IntTag { Value = age });
        if (Entity.Type?.Identifier == "minecraft:chicken") {
            ulong remaining = nextEggTick > Entity.SimulationAge ? nextEggTick - Entity.SimulationAge : 1;
            entityTag.Add("EggLayTime", new IntTag { Value = remaining > int.MaxValue ? int.MaxValue : (int)remaining });
        }
    }

    Entity? FindMate(Dimension dimension, ulong tick) {
        int cellX = (int)MathF.Floor(Entity.Position.X) >> 3;
        int cellZ = (int)MathF.Floor(Entity.Position.Z) >> 3;
        Entity? nearest = null;
        float nearestDistance = MateRangeSquared;
        for (int x = cellX - 3; x <= cellX + 3; x++) {
            for (int z = cellZ - 3; z <= cellZ + 3; z++) {
                foreach (Entity candidate in dimension.EntityIndex.GetCellEntities(x, z)) {
                    if (candidate == Entity || candidate.Dead || candidate.SpawnedDimension != dimension ||
                        candidate.Type?.Identifier != Entity.Type?.Identifier ||
                        !candidate.Flags.Get(ActorFlag.InLove) || candidate.Flags.Get(ActorFlag.Baby) ||
                        candidate.Flags.Get(ActorFlag.NoAi) || candidate.GetTrait<RideableTrait>() is { RiderCount: > 0 })
                        continue;
                    FarmAnimalTrait? partner = candidate.GetTrait<FarmAnimalTrait>();
                    if (partner is null || partner.age != 0 || partner.loveUntil <= tick ||
                        partner.mate is not null && partner.mate != Entity)
                        continue;
                    float dx = candidate.Position.X - Entity.Position.X;
                    float dy = candidate.Position.Y - Entity.Position.Y;
                    float dz = candidate.Position.Z - Entity.Position.Z;
                    float distance = dx * dx + dy * dy + dz * dz;
                    if (distance < nearestDistance) {
                        nearest = candidate;
                        nearestDistance = distance;
                    }
                }
            }
        }

        return nearest;
    }

    void Breed(Dimension dimension, Entity mate) {
        Entity child = new(Entity.Type);
        child.Position.X = (Entity.Position.X + mate.Position.X) * 0.5f;
        child.Position.Y = Math.Min(Entity.Position.Y, mate.Position.Y);
        child.Position.Z = (Entity.Position.Z + mate.Position.Z) * 0.5f;
        child.SetFlag(ActorFlag.Baby, true);
        child.Spawn(dimension);

        age = BreedCooldown;
        mate.GetTrait<FarmAnimalTrait>()!.age = BreedCooldown;
        loveUntil = 0;
        mate.GetTrait<FarmAnimalTrait>()!.loveUntil = 0;
        Entity.SetFlag(ActorFlag.InLove, false);
        mate.SetFlag(ActorFlag.InLove, false);
    }

    static bool IsBreedingFood(string? animal, string item) => animal switch {
        "minecraft:chicken" => Array.IndexOf(ChickenFoods, item) >= 0,
        "minecraft:pig" => Array.IndexOf(PigFoods, item) >= 0,
        "minecraft:cow" => Array.IndexOf(CowFoods, item) >= 0,
        "minecraft:sheep" => Array.IndexOf(SheepFoods, item) >= 0,
        _ => false
    };

    static void PlaySound(Dimension dimension, string sound, Entity entity) => dimension.Broadcast(new LevelSoundEventPacket {
        SoundEvent = sound,
        Position = new Vec3 { X = entity.Position.X, Y = entity.Position.Y, Z = entity.Position.Z },
        ActorIdentifier = entity.Type?.Identifier ?? string.Empty,
        ActorUniqueId = unchecked((long)entity.RuntimeId)
    }, entity);
}
