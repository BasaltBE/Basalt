using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Events.Players;

public sealed class PlayerBreakBlockEvent(Player player, BlockPos position, BlockPermutation permutation, ItemStack? tool) : Event {
    public readonly Player Player = player;
    public readonly Dimension Dimension = player.Dimension;
    public readonly BlockPos Position = position;
    public readonly BlockPermutation Permutation = permutation;
    public readonly ItemStack? Tool = tool;
}
