using BasaltBE.Basalt.Entities;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Worlds.Dimensions.Types;

public readonly record struct RaycastHit(
    RaycastHitType Type,
    Vec3 Position,
    float Distance,
    BlockPos? BlockPosition = null,
    BlockFace? Face = null,
    Entity? Entity = null
) {
    public Vec3? FaceLocation => Type == RaycastHitType.Block && BlockPosition is { } block
        ? new Vec3 { X = Position.X - block.X, Y = Position.Y - block.Y, Z = Position.Z - block.Z }
        : null;
}
