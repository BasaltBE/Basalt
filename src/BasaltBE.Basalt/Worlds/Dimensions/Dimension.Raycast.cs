using System.Numerics;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Geometry;
using BasaltBE.Basalt.Worlds.Dimensions.Types;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Worlds.Dimensions;

public sealed partial class Dimension {
    public RaycastHit? Raycast(Vec3 origin, Vec3 direction, float maxDistance, RaycastOptions? options = null) {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(direction);
        if (!float.IsFinite(origin.X) || !float.IsFinite(origin.Y) || !float.IsFinite(origin.Z))
            throw new ArgumentOutOfRangeException(nameof(origin));
        if (!float.IsFinite(direction.X) || !float.IsFinite(direction.Y) || !float.IsFinite(direction.Z))
            throw new ArgumentOutOfRangeException(nameof(direction));
        if (!float.IsFinite(maxDistance) || maxDistance < 0)
            throw new ArgumentOutOfRangeException(nameof(maxDistance));

        double directionLength = Math.Sqrt((double)direction.X * direction.X + (double)direction.Y * direction.Y + (double)direction.Z * direction.Z);
        if (directionLength == 0) throw new ArgumentException("Direction must not be zero.", nameof(direction));
        if (options is { BlockLayer: < 0 or > 1 }) throw new ArgumentOutOfRangeException(nameof(options));
        if (maxDistance > int.MaxValue / 4 ||
            Math.Abs((double)origin.X) + maxDistance > int.MaxValue / 2 ||
            Math.Abs((double)origin.Y) + maxDistance > int.MaxValue / 2 ||
            Math.Abs((double)origin.Z) + maxDistance > int.MaxValue / 2)
            throw new ArgumentOutOfRangeException(nameof(maxDistance));

        Vector3 rayOrigin = new(origin.X, origin.Y, origin.Z);
        Vector3 rayDirection = new(
            (float)(direction.X / directionLength),
            (float)(direction.Y / directionLength),
            (float)(direction.Z / directionLength)
        );
        RaycastHit? blockHit = options?.Blocks == false ? null : RaycastBlocks(rayOrigin, rayDirection, maxDistance, options?.BlockLayer ?? 0);
        float entityDistance = blockHit?.Distance ?? maxDistance;
        RaycastHit? entityHit = options?.Entities == false ? null : RaycastEntities(
            rayOrigin, rayDirection, entityDistance, options);

        if (entityHit is { } hitEntity && (blockHit is null || hitEntity.Distance < blockHit.Value.Distance))
            return hitEntity;
        return blockHit;
    }

    RaycastHit? RaycastBlocks(Vector3 origin, Vector3 direction, float maxDistance, int layer) {
        int x = (int)MathF.Floor(origin.X);
        int y = (int)MathF.Floor(origin.Y);
        int z = (int)MathF.Floor(origin.Z);
        int stepX = Math.Sign(direction.X);
        int stepY = Math.Sign(direction.Y);
        int stepZ = Math.Sign(direction.Z);
        float deltaX = stepX == 0 ? float.PositiveInfinity : MathF.Abs(1 / direction.X);
        float deltaY = stepY == 0 ? float.PositiveInfinity : MathF.Abs(1 / direction.Y);
        float deltaZ = stepZ == 0 ? float.PositiveInfinity : MathF.Abs(1 / direction.Z);
        float nextX = stepX > 0 ? x + 1 - origin.X : origin.X - x;
        float nextY = stepY > 0 ? y + 1 - origin.Y : origin.Y - y;
        float nextZ = stepZ > 0 ? z + 1 - origin.Z : origin.Z - z;
        float distance = 0;
        BlockFace? enteredFace = null;
        Span<BlockCollisionBox> boxes = stackalloc BlockCollisionBox[5];

        while (distance <= maxDistance) {
            float nextDistance = Math.Min(nextX, Math.Min(nextY, nextZ));
            float cellExit = Math.Min(nextDistance, maxDistance);
            if (y >= MinimumY && y <= MaximumY) {
                if (GetLoadedPermutation(x, y, z, layer) is not { } permutation)
                    return new RaycastHit(RaycastHitType.UnloadedChunk, PointAt(origin, direction, distance), distance,
                        new BlockPos { X = x, Y = y, Z = z }, enteredFace);

                int count = permutation.GetCollisionBoxes(boxes);
                RaycastHit? cellHit = null;
                for (int index = 0; index < count; index++) {
                    BlockCollisionBox box = boxes[index];
                    AxisAlignedBox bounds = new(
                        new Vector3(x + box.MinX, y + box.MinY, z + box.MinZ),
                        new Vector3(x + box.MaxX, y + box.MaxY, z + box.MaxZ)
                    );
                    if (!bounds.IntersectsSegment(origin, origin + direction * maxDistance,
                            out float fraction, out Vector3 normal))
                        continue;

                    float hitDistance = fraction * maxDistance;
                    if (hitDistance < distance - 1e-5f || hitDistance > cellExit + 1e-5f)
                        continue;
                    if (cellHit is { } previousHit && hitDistance >= previousHit.Distance) continue;

                    BlockFace? face = normal switch {
                        { X: < 0 } => BlockFace.West,
                        { X: > 0 } => BlockFace.East,
                        { Y: < 0 } => BlockFace.Down,
                        { Y: > 0 } => BlockFace.Up,
                        { Z: < 0 } => BlockFace.North,
                        { Z: > 0 } => BlockFace.South,
                        _ => enteredFace
                    };
                    cellHit = new RaycastHit(RaycastHitType.Block, PointAt(origin, direction, hitDistance), hitDistance,
                        new BlockPos { X = x, Y = y, Z = z }, face);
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

    RaycastHit? RaycastEntities(Vector3 origin, Vector3 direction, float maxDistance, RaycastOptions? options) {
        RaycastHit? nearest = null;
        foreach (Entity entity in GetEntities()) {
            if (entity.Dead || entity.Type is null || ReferenceEquals(entity, options?.IgnoredEntity) ||
                entity is Player player && (!player.Spawned || player.Disposed) ||
                options?.EntityFilter is { } filter && !filter(entity))
                continue;

            float halfWidth = Math.Max(entity.CollisionWidth, 0.05f) * 0.5f;
            float height = Math.Max(entity.GetCollisionHeight(), 0.05f);
            AxisAlignedBox bounds = new(
                new Vector3(entity.Position.X - halfWidth, entity.Position.Y, entity.Position.Z - halfWidth),
                new Vector3(entity.Position.X + halfWidth, entity.Position.Y + height, entity.Position.Z + halfWidth)
            );
            if (!bounds.IntersectsSegment(origin, origin + direction * maxDistance, out float fraction, out _)) continue;

            float distance = fraction * maxDistance;
            if (nearest is { } previousHit && distance >= previousHit.Distance) continue;
            nearest = new RaycastHit(RaycastHitType.Entity, PointAt(origin, direction, distance), distance, Entity: entity);
        }

        return nearest;
    }

    static Vec3 PointAt(Vector3 origin, Vector3 direction, float distance) => new() {
        X = origin.X + direction.X * distance,
        Y = origin.Y + direction.Y * distance,
        Z = origin.Z + direction.Z * distance
    };
}
