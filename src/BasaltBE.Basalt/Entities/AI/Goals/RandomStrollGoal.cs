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
        if (NextRandom(ref state) >= 1f / interval) return false;

        state.Speed = Math.Clamp(movement.EffectiveMovementSpeed * speedMultiplier, 0, 0.25f);
        if (state.Speed <= 0) return false;

        if (SelectDestination(entity, dimension, ref state)) {
            EntityPathfinder.FindPath(entity, dimension, state.DestinationX, state.DestinationY, state.DestinationZ, ArrivalRadiusSquared, ref state);
            state.PathTick = tick;
            if (state.PathLength > 0 || state.DirectPath) return true;
        }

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
        bool needsRepath = movement.HorizontalCollision || (!state.DirectPath && state.PathIndex >= state.PathLength);
        if (movement.Grounded && needsRepath && tick >= state.PathTick + 10) {
            EntityPathfinder.FindPath(entity, dimension, state.DestinationX, state.DestinationY, state.DestinationZ, ArrivalRadiusSquared, ref state);
            state.PathTick = tick;
        }
        if (state.PathIndex < state.PathLength || state.DirectPath || !movement.Grounded) return true;

        state.NextDecisionTick = tick + RetryDelay;
        return false;
    }

    bool SelectDestination(Entity entity, Dimension dimension, ref EntityGoalState state) {
        int originX = (int)MathF.Floor(entity.Position.X);
        int originY = (int)MathF.Floor(entity.Position.Y);
        int originZ = (int)MathF.Floor(entity.Position.Z);
        float width = entity.CollisionWidth;
        float height = entity.GetCollisionHeight();
        Chunk? cachedChunk = null;
        int cachedChunkX = int.MinValue;
        int cachedChunkZ = int.MinValue;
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
                if (!SafePosition(dimension, x, destinationY, z, width, height, ref cachedChunk, ref cachedChunkX, ref cachedChunkZ)) continue;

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
        EntityPathfinder.FollowRoute(entity, movement, ref state);
    }

    internal static bool SafePosition(Dimension dimension, int x, int y, int z, float width, float height) {
        Chunk? cachedChunk = null;
        int cachedChunkX = int.MinValue;
        int cachedChunkZ = int.MinValue;
        return SafePosition(dimension, x, y, z, width, height, ref cachedChunk, ref cachedChunkX, ref cachedChunkZ);
    }

    internal static bool SafePosition(
        Dimension dimension,
        int x,
        int y,
        int z,
        float width,
        float height,
        ref Chunk? cachedChunk,
        ref int cachedChunkX,
        ref int cachedChunkZ
    ) {
        if (y <= dimension.MinimumY || y + height > dimension.MaximumY + 1)
            return false;

        int chunkX = x >> 4;
        int chunkZ = z >> 4;
        Chunk? chunk;
        if (chunkX == cachedChunkX && chunkZ == cachedChunkZ) {
            chunk = cachedChunk;
        } else {
            chunk = dimension.GetChunk(chunkX, chunkZ);
            cachedChunk = chunk;
            cachedChunkX = chunkX;
            cachedChunkZ = chunkZ;
        }
        if (chunk is null) return false;

        BlockPermutation floor = chunk.GetPermutation(x & 15, y - 1, z & 15);
        if ((floor.GetCollisionInfo().Flags & BlockCollisionFlags.SafeFloor) == 0)
            return false;

        float halfWidth = width * 0.5f;
        float centerX = x + 0.5f;
        float centerZ = z + 0.5f;

        float entityMinX = centerX - halfWidth;
        float entityMaxX = centerX + halfWidth;
        float entityMinZ = centerZ - halfWidth;
        float entityMaxZ = centerZ + halfWidth;

        int minX = (int)MathF.Floor(entityMinX + CollisionEpsilon);
        int maxX = (int)MathF.Floor(entityMaxX - CollisionEpsilon);
        int minZ = (int)MathF.Floor(entityMinZ + CollisionEpsilon);
        int maxZ = (int)MathF.Floor(entityMaxZ - CollisionEpsilon);
        int maxY = (int)MathF.Ceiling(y + height - CollisionEpsilon);

        for (int blockX = minX; blockX <= maxX; blockX++) {
            int columnChunkX = blockX >> 4;
            int localX = blockX & 15;
            for (int blockZ = minZ; blockZ <= maxZ; blockZ++) {
                int columnChunkZ = blockZ >> 4;
                Chunk? columnChunk;
                if (columnChunkX == chunkX && columnChunkZ == chunkZ) {
                    columnChunk = chunk;
                } else if (columnChunkX == cachedChunkX && columnChunkZ == cachedChunkZ) {
                    columnChunk = cachedChunk;
                } else {
                    columnChunk = dimension.GetChunk(columnChunkX, columnChunkZ);
                    cachedChunk = columnChunk;
                    cachedChunkX = columnChunkX;
                    cachedChunkZ = columnChunkZ;
                }
                if (columnChunk is null) return false;

                int localZ = blockZ & 15;
                int column = BlockStorage.GetIndex(localX, 0, localZ);
                SubChunk? section = null;
                int sectionY = int.MinValue;
                for (int blockY = y; blockY <= maxY; blockY++) {
                    int subY = blockY >> 4;
                    if (subY != sectionY) {
                        sectionY = subY;
                        section = columnChunk.GetSubChunk(subY);
                    }
                    if (section is null) continue;

                    BlockPermutation block = section.GetPermutationAt(column + (blockY & 15));
                    CachedCollision info = block.GetCollisionInfo();
                    BlockCollisionFlags flags = info.Flags;
                    if ((flags & BlockCollisionFlags.PathBodyHazard) != 0) return false;
                    if ((flags & BlockCollisionFlags.Empty) != 0) continue;

                    BlockCollisionBox[] boxes = info.Boxes;
                    for (int boxIndex = 0; boxIndex < boxes.Length; boxIndex++) {
                        BlockCollisionBox box = boxes[boxIndex];
                        if (blockX + box.MaxX <= entityMinX || blockX + box.MinX >= entityMaxX ||
                            blockZ + box.MaxZ <= entityMinZ || blockZ + box.MinZ >= entityMaxZ ||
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
