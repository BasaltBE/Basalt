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
);
