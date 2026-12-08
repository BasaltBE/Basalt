using BasaltBE.Basalt.Blocks;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Worlds.Dimensions.Types;

public readonly record struct BlockRaycastHit(
    BlockPermutation Permutation,
    BlockPos BlockPosition,
    BlockFace Face,
    Vec3 Position,
    Vec3 FaceLocation,
    float Distance
);
