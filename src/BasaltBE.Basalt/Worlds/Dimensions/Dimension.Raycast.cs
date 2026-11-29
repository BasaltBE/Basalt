using System.Numerics;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Blocks.Traits;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Geometry;
using BasaltBE.Basalt.Worlds.Dimensions.Types;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Worlds.Dimensions;

public sealed partial class Dimension {
    public BlockRaycastHit? GetBlockFromRay(Vec3 origin, Vec3 direction, BlockRaycastOptions? options = null) {
        float maxDistance = options?.MaxDistance ?? BlockRaycastOptions.DefaultMaxDistance;
        int layer = options?.BlockLayer ?? 0;
        (Vector3 rayOrigin, Vector3 rayDirection) = PrepareRay(origin, direction, maxDistance, layer);

        BlockTraceHit? hit = TraceBlocks(
            rayOrigin,
            rayDirection,
            maxDistance,
            layer,
            options?.IncludeLiquidBlocks == true,
            options?.IncludePassableBlocks == true,
            options
        );
        if (hit is not { UnloadedChunk: false, Permutation: { } permutation } blockHit) return null;

        return new BlockRaycastHit(
            permutation,
            blockHit.BlockPosition,
            blockHit.Face,
            blockHit.Position,
            GetFaceLocation(blockHit.Position, blockHit.BlockPosition),
            blockHit.Distance
        );
    }

    public IReadOnlyList<EntityRaycastHit> GetEntitiesFromRay(Vec3 origin, Vec3 direction, EntityRaycastOptions? options = null) =>
        GetEntitiesFromRay(origin, direction, options, excluded: null);

    internal IReadOnlyList<EntityRaycastHit> GetEntitiesFromRay(
        Vec3 origin,
        Vec3 direction,
        EntityRaycastOptions? options,
        Entity? excluded
    ) {
        float maxDistance = options?.MaxDistance ?? EntityRaycastOptions.DefaultMaxDistance;
        int layer = options?.BlockLayer ?? 0;
        (Vector3 rayOrigin, Vector3 rayDirection) = PrepareRay(origin, direction, maxDistance, layer);

        float? blockDistance = null;
        if (options?.IgnoreBlockCollision != true) {
            BlockTraceHit? blockHit = TraceBlocks(
                rayOrigin,
                rayDirection,
                maxDistance,
                layer,
                options?.IncludeLiquidBlocks == true,
                options?.IncludePassableBlocks == true,
                filter: null
            );
            if (blockHit is { } hit) blockDistance = hit.Distance;
        }

        float entityLimit = blockDistance ?? maxDistance;
        List<EntityRaycastHit>? hits = null;
        foreach (Entity entity in GetEntities()) {
            if (!MatchesEntity(entity, options, excluded)) continue;
            if (!GetEntityBounds(entity).IntersectsRay(rayOrigin, rayDirection, entityLimit, out float distance, out _))
                continue;
            if (blockDistance is { } limit && distance >= limit) continue;

            hits ??= [];
            hits.Add(new EntityRaycastHit(entity, distance, PointAt(rayOrigin, rayDirection, distance)));
        }

        if (hits is null) return [];
        hits.Sort(static (left, right) => left.Distance.CompareTo(right.Distance));
        return hits;
    }

    public RaycastHit? Raycast(Vec3 origin, Vec3 direction, float maxDistance, RaycastOptions? options = null) {
        int layer = options?.BlockLayer ?? 0;
        (Vector3 rayOrigin, Vector3 rayDirection) = PrepareRay(origin, direction, maxDistance, layer);

        RaycastHit? blockHit = null;
        if (options?.Blocks != false &&
            TraceBlocks(
                rayOrigin,
                rayDirection,
                maxDistance,
                layer,
                options?.IncludeLiquidBlocks == true,
                options?.IncludePassableBlocks == true,
                filter: null
            ) is { } traced) {
            blockHit = new RaycastHit(
                traced.UnloadedChunk ? RaycastHitType.UnloadedChunk : RaycastHitType.Block,
                traced.Position,
                traced.Distance,
                traced.BlockPosition,
                traced.Face
            );
        }

        float entityDistance = blockHit?.Distance ?? maxDistance;
        RaycastHit? entityHit = options?.Entities == false
            ? null
            : FindNearestEntity(rayOrigin, rayDirection, entityDistance, options);

        if (entityHit is { } hitEntity && (blockHit is null || hitEntity.Distance < blockHit.Value.Distance))
            return hitEntity;
        return blockHit;
    }

    static (Vector3 Origin, Vector3 Direction) PrepareRay(Vec3 origin, Vec3 direction, float maxDistance, int layer) {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(direction);
        if (!float.IsFinite(origin.X) || !float.IsFinite(origin.Y) || !float.IsFinite(origin.Z))
            throw new ArgumentOutOfRangeException(nameof(origin));
        if (!float.IsFinite(direction.X) || !float.IsFinite(direction.Y) || !float.IsFinite(direction.Z))
            throw new ArgumentOutOfRangeException(nameof(direction));
        if (!float.IsFinite(maxDistance) || maxDistance < 0)
            throw new ArgumentOutOfRangeException(nameof(maxDistance));

        double directionLength = Math.Sqrt(
            (double)direction.X * direction.X +
            (double)direction.Y * direction.Y +
            (double)direction.Z * direction.Z
        );
        if (directionLength == 0) throw new ArgumentException("Direction must not be zero.", nameof(direction));
        if ((uint)layer > 1) throw new ArgumentOutOfRangeException(nameof(layer), "A subchunk supports two block layers.");
        if (maxDistance > int.MaxValue / 4 ||
            Math.Abs((double)origin.X) + maxDistance > int.MaxValue / 2 ||
            Math.Abs((double)origin.Y) + maxDistance > int.MaxValue / 2 ||
            Math.Abs((double)origin.Z) + maxDistance > int.MaxValue / 2)
            throw new ArgumentOutOfRangeException(nameof(maxDistance));

        return (
            new Vector3(origin.X, origin.Y, origin.Z),
            new Vector3(
                (float)(direction.X / directionLength),
                (float)(direction.Y / directionLength),
                (float)(direction.Z / directionLength)
            )
        );
    }

    BlockTraceHit? TraceBlocks(
        Vector3 origin,
        Vector3 direction,
        float maxDistance,
        int layer,
        bool includeLiquids,
        bool includePassable,
        BlockFilter? filter
    ) {
        int x = (int)MathF.Floor(origin.X);
        int y = (int)MathF.Floor(origin.Y);
        int z = (int)MathF.Floor(origin.Z);
        int stepX = Math.Sign(direction.X);
        int stepY = Math.Sign(direction.Y);
        int stepZ = Math.Sign(direction.Z);
        float deltaX = stepX == 0 ? float.PositiveInfinity : MathF.Abs(1 / direction.X);
        float deltaY = stepY == 0 ? float.PositiveInfinity : MathF.Abs(1 / direction.Y);
        float deltaZ = stepZ == 0 ? float.PositiveInfinity : MathF.Abs(1 / direction.Z);

        BlockFace? enteredFace = null;
        if (maxDistance > 0) {
            if (stepX < 0 && origin.X == x) {
                x--;
                enteredFace = BlockFace.East;
            }
            if (stepY < 0 && origin.Y == y) {
                y--;
                enteredFace = BlockFace.Up;
            }
            if (stepZ < 0 && origin.Z == z) {
                z--;
                enteredFace = BlockFace.South;
            }
        }

        float nextX = stepX == 0 ? float.PositiveInfinity : (stepX > 0 ? x + 1 - origin.X : origin.X - x) * deltaX;
        float nextY = stepY == 0 ? float.PositiveInfinity : (stepY > 0 ? y + 1 - origin.Y : origin.Y - y) * deltaY;
        float nextZ = stepZ == 0 ? float.PositiveInfinity : (stepZ > 0 ? z + 1 - origin.Z : origin.Z - z) * deltaZ;
        float distance = 0;
        Span<BlockCollisionBox> boxes = stackalloc BlockCollisionBox[5];

        while (distance <= maxDistance) {
            float nextDistance = Math.Min(nextX, Math.Min(nextY, nextZ));
            float cellExit = Math.Min(nextDistance, maxDistance);

            if (y >= MinimumY && y <= MaximumY) {
                if (GetLoadedPermutation(x, y, z, layer) is not { } permutation) {
                    return new BlockTraceHit(
                        UnloadedChunk: true,
                        Permutation: null,
                        new BlockPos { X = x, Y = y, Z = z },
                        enteredFace ?? FallbackFace(direction),
                        PointAt(origin, direction, distance),
                        distance
                    );
                }

                BlockTraceHit? cellHit = null;
                if (filter is null || filter.Matches(permutation)) {
                    int count = GetBlockRayShapes(permutation, boxes, includeLiquids, includePassable);
                    TestCellBoxes(
                        origin, direction, maxDistance, distance, cellExit,
                        x, y, z, enteredFace, permutation, boxes[..count], ref cellHit
                    );
                }

                if (layer == 0 && includeLiquids &&
                    GetLoadedPermutation(x, y, z, 1) is { } liquidLayer &&
                    IsLiquid(liquidLayer) &&
                    (filter is null || filter.Matches(liquidLayer))) {
                    boxes[0] = new BlockCollisionBox(0, 0, 0, 1, FluidTrait.SurfaceHeight(liquidLayer), 1);
                    TestCellBoxes(
                        origin, direction, maxDistance, distance, cellExit,
                        x, y, z, enteredFace, liquidLayer, boxes[..1], ref cellHit
                    );
                }

                if (cellHit is { } nearestHit) return nearestHit;
            }

            if (nextDistance > maxDistance || float.IsPositiveInfinity(nextDistance)) return null;
            if (nextX <= nextY && nextX <= nextZ) {
                x += stepX;
                distance = nextX;
                nextX += deltaX;
                enteredFace = stepX > 0 ? BlockFace.West : BlockFace.East;
            } else if (nextY <= nextZ) {
                y += stepY;
                distance = nextY;
                nextY += deltaY;
                enteredFace = stepY > 0 ? BlockFace.Down : BlockFace.Up;
            } else {
                z += stepZ;
                distance = nextZ;
                nextZ += deltaZ;
                enteredFace = stepZ > 0 ? BlockFace.North : BlockFace.South;
            }
        }

        return null;
    }

    static void TestCellBoxes(
        Vector3 origin,
        Vector3 direction,
        float maxDistance,
        float cellEntry,
        float cellExit,
        int x,
        int y,
        int z,
        BlockFace? enteredFace,
        BlockPermutation permutation,
        ReadOnlySpan<BlockCollisionBox> boxes,
        ref BlockTraceHit? best
    ) {
        for (int index = 0; index < boxes.Length; index++) {
            BlockCollisionBox box = boxes[index];
            AxisAlignedBox bounds = new(
                new Vector3(x + box.MinX, y + box.MinY, z + box.MinZ),
                new Vector3(x + box.MaxX, y + Math.Min(box.MaxY, 1f), z + box.MaxZ)
            );
            if (!bounds.IntersectsRay(origin, direction, maxDistance, out float hitDistance, out Vector3 normal))
                continue;
            if (hitDistance < cellEntry - 1e-5f || hitDistance > cellExit + 1e-5f)
                continue;
            if (best is { } previous && hitDistance >= previous.Distance)
                continue;

            BlockFace face = normal switch {
                { X: < 0 } => BlockFace.West,
                { X: > 0 } => BlockFace.East,
                { Y: < 0 } => BlockFace.Down,
                { Y: > 0 } => BlockFace.Up,
                { Z: < 0 } => BlockFace.North,
                { Z: > 0 } => BlockFace.South,
                _ => enteredFace ?? FallbackFace(direction)
            };
            best = new BlockTraceHit(
                UnloadedChunk: false,
                permutation,
                new BlockPos { X = x, Y = y, Z = z },
                face,
                PointAt(origin, direction, hitDistance),
                hitDistance
            );
        }
    }

    static int GetBlockRayShapes(
        BlockPermutation permutation,
        Span<BlockCollisionBox> boxes,
        bool includeLiquids,
        bool includePassable
    ) {
        int count = permutation.GetCollisionBoxes(boxes);
        if (count > 0 || (!includeLiquids && !includePassable)) return count;

        BlockType? type = BlockPalette.FindType(permutation.Identifier);
        if (type?.Air == true || permutation.Identifier is "minecraft:air" or "minecraft:cave_air" or "minecraft:void_air")
            return 0;

        if (IsLiquid(permutation, type)) {
            if (!includeLiquids) return 0;
            boxes[0] = new BlockCollisionBox(0, 0, 0, 1, FluidTrait.SurfaceHeight(permutation), 1);
            return 1;
        }

        if (!includePassable) return 0;
        boxes[0] = type?.SelectionBox ?? new BlockCollisionBox(0, 0, 0, 1, 1, 1);
        return 1;
    }

    static bool IsLiquid(BlockPermutation permutation, BlockType? type = null) =>
        type?.Liquid == true ||
        permutation.Identifier is "minecraft:water" or "minecraft:flowing_water" or "minecraft:lava" or "minecraft:flowing_lava" ||
        (type is null && BlockPalette.FindType(permutation.Identifier)?.Liquid == true);

    RaycastHit? FindNearestEntity(Vector3 origin, Vector3 direction, float maxDistance, RaycastOptions? options) {
        RaycastHit? nearest = null;
        foreach (Entity entity in GetEntities()) {
            if (entity.Dead || entity.Type is null || ReferenceEquals(entity, options?.IgnoredEntity) ||
                entity is Player { Spawned: false } or Player { Disposed: true } ||
                options?.EntityFilter is { } filter && !filter(entity))
                continue;

            if (!GetEntityBounds(entity).IntersectsRay(origin, direction, maxDistance, out float distance, out _))
                continue;
            if (nearest is { } previousHit && distance >= previousHit.Distance)
                continue;

            nearest = new RaycastHit(RaycastHitType.Entity, PointAt(origin, direction, distance), distance, Entity: entity);
        }

        return nearest;
    }

    static bool MatchesEntity(Entity entity, EntityRaycastOptions? options, Entity? excluded) {
        if (options is not null) return options.Matches(entity, excluded);
        return !entity.Dead &&
            entity.Type is not null &&
            !ReferenceEquals(entity, excluded) &&
            entity is not (Player { Spawned: false } or Player { Disposed: true });
    }

    static AxisAlignedBox GetEntityBounds(Entity entity) {
        float halfWidth = Math.Max(entity.CollisionWidth, 0.05f) * 0.5f;
        float height = Math.Max(entity.GetCollisionHeight(), 0.05f);
        return new AxisAlignedBox(
            new Vector3(entity.Position.X - halfWidth, entity.Position.Y, entity.Position.Z - halfWidth),
            new Vector3(entity.Position.X + halfWidth, entity.Position.Y + height, entity.Position.Z + halfWidth)
        );
    }

    static BlockFace FallbackFace(Vector3 direction) {
        float absX = MathF.Abs(direction.X);
        float absY = MathF.Abs(direction.Y);
        float absZ = MathF.Abs(direction.Z);
        if (absX >= absY && absX >= absZ) return direction.X > 0 ? BlockFace.West : BlockFace.East;
        if (absY >= absZ) return direction.Y > 0 ? BlockFace.Down : BlockFace.Up;
        return direction.Z > 0 ? BlockFace.North : BlockFace.South;
    }

    static Vec3 GetFaceLocation(Vec3 position, BlockPos block) => new() {
        X = position.X - block.X,
        Y = position.Y - block.Y,
        Z = position.Z - block.Z
    };

    static Vec3 PointAt(Vector3 origin, Vector3 direction, float distance) => new() {
        X = origin.X + direction.X * distance,
        Y = origin.Y + direction.Y * distance,
        Z = origin.Z + direction.Z * distance
    };

    readonly record struct BlockTraceHit(
        bool UnloadedChunk,
        BlockPermutation? Permutation,
        BlockPos BlockPosition,
        BlockFace Face,
        Vec3 Position,
        float Distance
    );
}
