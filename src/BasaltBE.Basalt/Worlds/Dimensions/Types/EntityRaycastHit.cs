using BasaltBE.Basalt.Entities;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Worlds.Dimensions.Types;

public readonly record struct EntityRaycastHit(
    Entity Entity,
    float Distance,
    Vec3 Position
);
