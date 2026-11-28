using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Worlds;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Events.Blocks;

/// <summary>Fires before a block forms. Change Permutation to replace the result, or cancel to keep the previous block.</summary>
public sealed class BlockFormEvent(
    Dimension dimension,
    BlockPos position,
    BlockPermutation previousPermutation,
    BlockPermutation permutation
) : Event {
    public readonly Dimension Dimension = dimension;
    public readonly World? World = dimension.World;
    public readonly BlockPos Position = position;
    public readonly BlockPermutation PreviousPermutation = previousPermutation;
    public BlockPermutation Permutation = permutation;
}
