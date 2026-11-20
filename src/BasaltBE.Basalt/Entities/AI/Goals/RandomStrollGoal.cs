using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Basalt.Entities.AI;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Basalt.Worlds.Dimensions.Chunks;

namespace BasaltBE.Basalt.Entities.AI.Goals;

internal sealed class RandomStrollGoal(
    int priority,
    int order,
    int interval,
    int distance,
    int yDistance,
    float speedMultiplier
) : EntityGoal(priority, order) {
    private const int CandidateLimit = 8;
    private const int RetryDelay = 20;
    private const float ArrivalRadiusSquared = 0.16f;
    private const float CollisionEpsilon = 0.001f;

    public override EntityGoalControl Controls => EntityGoalControl.Move | EntityGoalControl.Jump;

    public override bool CanStart(
        Entity entity,
        Dimension dimension,
        EntityMovementTrait movement,
        ref EntityGoalState state,
        ulong tick
    ) {
        if (tick < state.NextDecisionTick || !movement.Grounded) return false;

        state.NextDecisionTick = tick + (ulong)interval + (ulong)(NextRandom(ref state) * interval);
        state.Speed = Math.Clamp(movement.MovementSpeed * speedMultiplier, 0, 0.25f);
        if (state.Speed <= 0) return false;

        if (!SelectDestination(entity, dimension, ref state)) return false;
        EntityPathfinder.FindPath(entity, dimension, state.DestinationX, state.DestinationY, state.DestinationZ, ArrivalRadiusSquared, ref state);
        state.PathIndex = 0;
        state.PathTick = tick;
        if (state.PathLength > 0 || state.DirectPath) return true;

        state.NextDecisionTick = tick + RetryDelay;
        return false;
    }

    public override bool CanContinue(
        Entity entity,
        Dimension dimension,
        EntityMovementTrait movement,
        ref EntityGoalState state,
        ulong tick
    ) {
        if (entity.Dead || state.Speed <= 0) return false;

        float dx = state.DestinationX - entity.Position.X;
        float dz = state.DestinationZ - entity.Position.Z;
        float distanceSquared = dx * dx + dz * dz;
        if (distanceSquared <= ArrivalRadiusSquared && MathF.Abs(entity.Position.Y - state.DestinationY) <= 0.25f)
            return false;
        if (movement.HorizontalCollision || tick >= state.PathTick + 10 || !state.DirectPath &&
            (state.Path is null || state.PathLength > 0 && state.PathIndex >= state.PathLength)) {
            EntityPathfinder.FindPath(entity, dimension, state.DestinationX, state.DestinationY, state.DestinationZ, ArrivalRadiusSquared, ref state);
            state.PathIndex = 0;
            state.PathTick = tick;
        }
        if (state.PathLength > 0 || state.DirectPath) return true;

        state.NextDecisionTick = tick + RetryDelay;
        return false;
    }

    bool SelectDestination(Entity entity, Dimension dimension, ref EntityGoalState state) {
        int originX = (int)MathF.Floor(entity.Position.X);
        int originY = (int)MathF.Floor(entity.Position.Y);
        int originZ = (int)MathF.Floor(entity.Position.Z);
        for (int candidate = 0; candidate < CandidateLimit; candidate++) {
            int offsetX = (int)(NextRandom(ref state) * (distance * 2 + 1)) - distance;
            int offsetZ = (int)(NextRandom(ref state) * (distance * 2 + 1)) - distance;
            if (offsetX == 0 && offsetZ == 0) continue;

            int x = originX + offsetX;
            int z = originZ + offsetZ;
            int verticalRange = yDistance * 2 + 1;
            int firstOffset = (int)(NextRandom(ref state) * verticalRange);
            bool found = false;
            for (int vertical = 0; vertical < verticalRange; vertical++) {
                int destinationY = originY + (firstOffset + vertical) % verticalRange - yDistance;
                if (!SafePosition(dimension, x, destinationY, z, entity.CollisionWidth, entity.GetCollisionHeight())) continue;

                state.DestinationY = destinationY;
                found = true;
                break;
            }
            if (!found) continue;

            state.DestinationX = x + 0.5f;
            state.DestinationZ = z + 0.5f;
            return true;
        }

        return false;
    }

    public override void Tick(Entity entity, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) {
        using ProfilerZone profile = Profiler.Zone("RandomStroll.Tick");
        if (state.DirectPath) {
            float directX = state.DestinationX - entity.Position.X;
            float directZ = state.DestinationZ - entity.Position.Z;
            float distanceSquared = directX * directX + directZ * directZ;
            if (distanceSquared > 0.0001f) {
                float scale = state.Speed / MathF.Sqrt(distanceSquared);
                movement.AiMotionX = directX * scale;
                movement.AiMotionZ = directZ * scale;
                entity.Rotation.Y = MathF.Atan2(-directX, directZ) * (180 / MathF.PI);
                entity.HeadRotation = entity.Rotation.Y;
            }
            return;
        }

        while (state.Path is { } path && state.PathIndex < state.PathLength) {
            (int X, int Y, int Z) next = path[state.PathIndex];
            float distanceSquared = (next.X + 0.5f - entity.Position.X) * (next.X + 0.5f - entity.Position.X) +
                (next.Z + 0.5f - entity.Position.Z) * (next.Z + 0.5f - entity.Position.Z);
            if (distanceSquared >= ArrivalRadiusSquared || MathF.Abs(next.Y - entity.Position.Y) >= 0.5f) break;
            state.PathIndex++;
        }
        if (state.Path is not { } route || state.PathIndex >= state.PathLength) return;

        (int X, int Y, int Z) waypoint = route[state.PathIndex];
        float dx = waypoint.X + 0.5f - entity.Position.X;
        float dz = waypoint.Z + 0.5f - entity.Position.Z;
        float lengthSquared = dx * dx + dz * dz;
        if (lengthSquared <= 0.0001f) return;

        float inverseLength = 1 / MathF.Sqrt(lengthSquared);
        movement.AiMotionX = dx * inverseLength * state.Speed;
        movement.AiMotionZ = dz * inverseLength * state.Speed;
        if (waypoint.Y > MathF.Floor(entity.Position.Y) && movement.Grounded) movement.AiJump = true;
        entity.Rotation.Y = MathF.Atan2(-dx, dz) * (180 / MathF.PI);
        entity.HeadRotation = entity.Rotation.Y;
    }

    internal static bool SafePosition(Dimension dimension, int x, int y, int z, float width, float height) {
        int chunkX = x >> 4;
        int chunkZ = z >> 4;
        if (y <= dimension.MinimumY || y + height > dimension.MaximumY + 1 ||
            dimension.GetChunk(chunkX, chunkZ) is not { } chunk)
            return false;

        BlockPermutation floor = chunk.GetPermutation(x & 15, y - 1, z & 15);
        if (floor.Identifier is "minecraft:magma" or "minecraft:fire" or "minecraft:soul_fire" or "minecraft:cactus")
            return false;
        Span<BlockCollisionBox> boxes = stackalloc BlockCollisionBox[5];
        int floorCount = floor.GetCollisionBoxes(boxes);
        bool supported = false;
        for (int index = 0; index < floorCount; index++) {
            BlockCollisionBox box = boxes[index];
            if (box.MaxY >= 1 - CollisionEpsilon &&
                0.5f >= box.MinX && 0.5f <= box.MaxX &&
                0.5f >= box.MinZ && 0.5f <= box.MaxZ) {
                supported = true;
                break;
            }
        }
        if (!supported) return false;

        float halfWidth = width * 0.5f;
        int minX = (int)MathF.Floor(x + 0.5f - halfWidth + CollisionEpsilon);
        int maxX = (int)MathF.Floor(x + 0.5f + halfWidth - CollisionEpsilon);
        int minZ = (int)MathF.Floor(z + 0.5f - halfWidth + CollisionEpsilon);
        int maxZ = (int)MathF.Floor(z + 0.5f + halfWidth - CollisionEpsilon);
        int maxY = (int)MathF.Ceiling(y + height - CollisionEpsilon);
        for (int blockX = minX; blockX <= maxX; blockX++) {
            for (int blockZ = minZ; blockZ <= maxZ; blockZ++) {
                int columnChunkX = blockX >> 4;
                int columnChunkZ = blockZ >> 4;
                Chunk? columnChunk = columnChunkX == chunkX && columnChunkZ == chunkZ
                    ? chunk
                    : dimension.GetChunk(columnChunkX, columnChunkZ);
                if (columnChunk is null) return false;

                int localX = blockX & 15;
                int localZ = blockZ & 15;
                for (int blockY = y; blockY <= maxY; blockY++) {
                    BlockPermutation block = columnChunk.GetPermutation(localX, blockY, localZ);
                    if (block.Identifier is "minecraft:water" or "minecraft:flowing_water" or
                        "minecraft:lava" or "minecraft:flowing_lava" or "minecraft:fire" or
                        "minecraft:soul_fire" or "minecraft:magma" or "minecraft:cactus")
                        return false;

                    int count = block.GetCollisionBoxes(boxes);
                    for (int boxIndex = 0; boxIndex < count; boxIndex++) {
                        BlockCollisionBox box = boxes[boxIndex];
                        if (blockX + box.MaxX <= x + 0.5f - halfWidth || blockX + box.MinX >= x + 0.5f + halfWidth ||
                            blockZ + box.MaxZ <= z + 0.5f - halfWidth || blockZ + box.MinZ >= z + 0.5f + halfWidth ||
                            box.MaxY <= y - blockY || box.MinY >= y + height - blockY)
                            continue;
                        return false;
                    }
                }
            }
        }

        return true;
    }

    static float NextRandom(ref EntityGoalState state) {
        uint value = state.RandomState;
        value ^= value << 13;
        value ^= value >> 17;
        value ^= value << 5;
        state.RandomState = value;
        return (value >> 8) * (1f / 16777216f);
    }
}
