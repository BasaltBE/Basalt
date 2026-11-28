using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Items.Traits;

internal abstract class ItemTrait {
    internal virtual bool? BeforeBlockInteraction(
        Player player, PlayerInventoryTrait inventory, ItemStack item, BlockPermutation clicked, BlockPos position, byte face, int slot
    ) => null;

    internal virtual bool? UseOnBlock(
        Player player, PlayerInventoryTrait inventory, ItemStack item, BlockPos position, byte face, int slot
    ) => null;

    internal virtual bool? Dispense(ItemStack item, Dimension dimension, int x, int y, int z) => null;
}
