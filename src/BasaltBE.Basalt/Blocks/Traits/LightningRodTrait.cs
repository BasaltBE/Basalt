using BasaltBE.Basalt.Blocks.Traits.Types;
using BasaltBE.Basalt.Worlds.Dimensions;

namespace BasaltBE.Basalt.Blocks.Traits;

[BlockTraitAppliesTo("minecraft:lightning_rod")]
public sealed class LightningRodTrait : BlockTrait {
    internal override bool HasScheduledUpdates => true;

    internal static void Power(Dimension dimension, int x, int y, int z, BlockPermutation rod) {
        if (rod.State.Values.GetValueOrDefault("powered_bit") is not true &&
            BlockPalette.Find(rod.Identifier, rod.State, "powered_bit", true) is { } powered &&
            dimension.SetPermutation(x, y, z, powered)) {
            dimension.BroadcastBlockUpdate(x, y, z, powered);
            dimension.UpdateNeighbors(x, y, z);
        }

        dimension.CancelScheduledBlockUpdate(x, y, z);
        dimension.ScheduleBlockUpdate(x, y, z, 8);
    }

    internal override void OnScheduledUpdate(Dimension dimension, int x, int y, int z, BlockPermutation current) {
        if (current.State.Values.GetValueOrDefault("powered_bit") is not true ||
            BlockPalette.Find(current.Identifier, current.State, "powered_bit", false) is not { } unpowered ||
            !dimension.SetPermutation(x, y, z, unpowered))
            return;

        dimension.BroadcastBlockUpdate(x, y, z, unpowered);
        dimension.UpdateNeighbors(x, y, z);
    }
}
