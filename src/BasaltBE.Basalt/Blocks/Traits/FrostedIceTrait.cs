using BasaltBE.Basalt.Blocks.Traits.Types;
using BasaltBE.Basalt.Worlds.Dimensions;

namespace BasaltBE.Basalt.Blocks.Traits;

[BlockTraitAppliesTo("minecraft:frosted_ice")]
public sealed class FrostedIceTrait : BlockTrait {
    public override void OnPlaced(Dimension dimension, int x, int y, int z) =>
        dimension.ScheduleBlockUpdate(x, y, z, (ulong)Random.Shared.Next(60, 121));

    internal override void OnScheduledUpdate(Dimension dimension, int x, int y, int z, BlockPermutation current) {
        if (current.State.Values.GetValueOrDefault("age") is not int age) return;

        BlockPermutation? next = age < 3
            ? BlockPalette.Find(current.Identifier, current.State, "age", age + 1)
            : BlockPalette.FindDefaultPermutation("minecraft:water");
        if (next is null || !dimension.SetPermutation(x, y, z, next)) return;

        dimension.BroadcastBlockUpdate(x, y, z, next);
        if (age < 3) dimension.ScheduleBlockUpdate(x, y, z, (ulong)Random.Shared.Next(20, 41));
        else BlockPalette.OnPlaced(next.Identifier, dimension, x, y, z);
        dimension.UpdateNeighbors(x, y, z);
    }
}
