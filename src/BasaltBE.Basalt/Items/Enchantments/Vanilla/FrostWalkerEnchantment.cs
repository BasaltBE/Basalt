using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class FrostWalkerEnchantment() : Enchantment(
    "minecraft:frost_walker", 2, static item => item.ArmorSlot == ArmorSlot.Feet, (short)EnchantType.FrostWalker, 4,
    "minecraft:depth_strider"
) {
    internal static bool PreventsMagmaDamage(ItemStack boots) =>
        boots.GetEnchantmentLevel(EnchantmentPalette.FrostWalker) > 0;

    internal static void OnStep(ItemStack boots, Dimension dimension, int x, int y, int z) {
        int level = boots.GetEnchantmentLevel(EnchantmentPalette.FrostWalker);
        if (level <= 0 || BlockPalette.FindDefaultPermutation("minecraft:frosted_ice") is not { } ice) return;

        int radius = Math.Min(16, 2 + level);
        for (int dx = -radius; dx <= radius; dx++) {
            for (int dz = -radius; dz <= radius; dz++) {
                if (dx * dx + dz * dz > radius * radius) continue;

                int targetX = x + dx;
                int targetZ = z + dz;
                if (dimension.GetLoadedPermutation(targetX, y, targetZ) is not { Identifier: "minecraft:water" } water ||
                    water.State.Values.GetValueOrDefault("liquid_depth") is not 0 ||
                    dimension.GetLoadedPermutation(targetX, y + 1, targetZ) is not {
                        Identifier: "minecraft:air" or "minecraft:cave_air" or "minecraft:void_air"
                    } ||
                    !dimension.SetPermutation(targetX, y, targetZ, ice))
                    continue;

                dimension.BroadcastBlockUpdate(targetX, y, targetZ, ice);
                BlockPalette.OnPlaced(ice.Identifier, dimension, targetX, y, targetZ);
                dimension.UpdateNeighbors(targetX, y, targetZ);
            }
        }
    }
}
